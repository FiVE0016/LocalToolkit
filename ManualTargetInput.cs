using System.Diagnostics;
using System.Reflection;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Hooking;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using ClientFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace LocalToolkit;

internal sealed unsafe class ManualTargetInput : IDisposable
{
    private delegate void ProcessWorldTargetSelection(TargetSystem* system, GameObjectArray* objects, nint camera);

    private const string WorldSelectionSignature = "40 57 48 83 EC 40 48 89 5C 24 50 48 8B F9 48 89 6C 24 58 48 89 74 24 60 49 8B F0 4C 89 74 24 38";
    private const int WorldSelectionSetterCallOffset = 0x3F5;

    [Flags]
    private enum Intent { None = 0, Select = 1, Clear = 2 }

    private readonly record struct KeybindIntent(Intent Buttons, ulong SoftTarget)
    {
        internal bool IsEmpty => Buttons == Intent.None && SoftTarget == 0;

        internal bool Matches(ulong candidate, ulong current) => candidate == 0
            ? current != 0 && (Buttons & Intent.Clear) != 0
            : (Buttons & Intent.Select) != 0 || candidate == SoftTarget;
    }

    private static readonly InputId[] SelectionInputs =
    [
        InputId.TARGET, InputId.TARGET_LEFT, InputId.TARGET_RIGHT, InputId.TARGET_NEXT,
        InputId.TARGET_PREV, InputId.TARGET_LIST_UP, InputId.TARGET_LIST_DOWN, InputId.TARGET_SELECT,
        InputId.TARGET_TTOT, InputId.TARGET_LASTTARGET, InputId.TARGET_LASTENEMY, InputId.TARGET_LASTATTACKER,
        InputId.TARGET_CLOSEST_ENEMY, InputId.TARGET_CLOSEST_PC, InputId.TARGET_CLOSEST_NPC,
        InputId.TARGET_ENEMY_LIST_UP_KEY, InputId.TARGET_ENEMY_LIST_DOWN_KEY,
        InputId.TARGET_ENEMY_LIST_UP_PAD, InputId.TARGET_ENEMY_LIST_DOWN_PAD,
    ];

    private static readonly string[] TargetLists = ["_PartyList", "_EnemyList", "_AllianceList1", "_AllianceList2"];
    private const MouseButtonFlags SelectButtons = MouseButtonFlags.LBUTTON | MouseButtonFlags.RBUTTON;
    private readonly IAddonLifecycle lifecycle;
    private readonly IFramework framework;
    private readonly IPluginLog log;
    private readonly IDalamudPluginInterface? pluginInterface;
    private readonly Func<bool> active;
    private readonly Func<ulong, bool, bool> allowChange;
    private readonly Action<ulong> manualChanged;
    private readonly Func<bool>? automationPaused;
    private readonly Func<TargetBorrower, bool>? canBorrow;
    private readonly Action<TargetBorrower, ulong>? borrowedChanged;
    private readonly Func<bool>? canAcceptNativeClear;
    private readonly Hook<TargetSystem.Delegates.SetHardTarget> setter;
    private readonly Hook<TargetSystem.Delegates.HandleTargetingKeybinds> keybinds;
    private readonly Hook<ProcessWorldTargetSelection>? worldSelection;
    private KeybindIntent keybindIntent;
    private bool observedInSetter;
    private uint? usedMouseFrame;
    private int targetListDepth;
    private int worldSelectionDepth;
    private ulong targetBeforeListEvent;
    private bool observedInListSetter;
    private long nextWarning;
    private bool disposed;

    internal ManualTargetInput(IAddonLifecycle lifecycle, ISigScanner scanner, IGameInteropProvider interop, IFramework framework,
        IPluginLog log, Func<bool> active, Func<ulong, bool, bool> allowChange, Action<ulong> manualChanged,
        Func<bool>? automationPaused = null, Func<TargetBorrower, bool>? canBorrow = null,
        Action<TargetBorrower, ulong>? borrowedChanged = null, Func<bool>? canAcceptNativeClear = null,
        IDalamudPluginInterface? pluginInterface = null)
    {
        this.lifecycle = lifecycle;
        this.framework = framework;
        this.log = log;
        this.pluginInterface = pluginInterface;
        this.active = active;
        this.allowChange = allowChange;
        this.manualChanged = manualChanged;
        this.automationPaused = automationPaused;
        this.canBorrow = canBorrow;
        this.borrowedChanged = borrowedChanged;
        this.canAcceptNativeClear = canAcceptNativeClear;
        setter = interop.HookFromAddress<TargetSystem.Delegates.SetHardTarget>(
            TargetSystem.Addresses.SetHardTarget.Value, OnSetTarget);
        try
        {
            keybinds = interop.HookFromAddress<TargetSystem.Delegates.HandleTargetingKeybinds>(
                TargetSystem.Addresses.HandleTargetingKeybinds.Value, OnTargetKeybinds);
            try
            {
                setter.Enable();
                keybinds.Enable();
                lifecycle.RegisterListener(AddonEvent.PreReceiveEvent, TargetLists, BeginTargetListEvent);
                lifecycle.RegisterListener(AddonEvent.PostReceiveEvent, TargetLists, EndTargetListEvent);
            }
            catch
            {
                lifecycle.UnregisterListener(BeginTargetListEvent, EndTargetListEvent);
                keybinds.Dispose();
                throw;
            }
        }
        catch { setter.Dispose(); throw; }

        try
        {
            if (scanner.TryScanText(WorldSelectionSignature, out var address) && CallsHardTargetSetter(address))
            {
                worldSelection = interop.HookFromAddress<ProcessWorldTargetSelection>(address, OnWorldSelection);
                worldSelection.Enable();
                log.Information("游戏场景鼠标选敌接口已就绪。");
            }
            else
                log.Warning("当前游戏版本的场景点击入口尚未确认，已使用鼠标悬停识别。");
        }
        catch (Exception error)
        {
            worldSelection?.Dispose();
            worldSelection = null;
            log.Warning(error, "场景点击接口暂不可用，已使用鼠标悬停识别。");
        }
    }

    internal bool Ready => !disposed && setter.IsEnabled && keybinds.IsEnabled;

    private bool Capture(TargetSystem* system) =>
        !disposed && active() && framework.IsInFrameworkUpdateThread && system != null && system == TargetSystem.Instance();

    private static ulong Id(GameObject* obj) => obj == null ? 0 : obj->GetGameObjectId().Id;

    private static bool CallsHardTargetSetter(nint function)
    {
        // In the verified world-click routine this call follows the native click and object validation.
        var call = (byte*)function + WorldSelectionSetterCallOffset;
        return *call == 0xE8 && (nint)(call + 5 + System.Runtime.CompilerServices.Unsafe.ReadUnaligned<int>(call + 1)) ==
            TargetSystem.Addresses.SetHardTarget.Value;
    }

    private void OnWorldSelection(TargetSystem* system, GameObjectArray* objects, nint camera)
    {
        var capture = false;
        try { capture = Capture(system); }
        catch (Exception error) { Warn(error); }
        if (!capture)
        {
            worldSelection!.OriginalDisposeSafe(system, objects, camera);
            return;
        }

        ++worldSelectionDepth;
        try { worldSelection!.OriginalDisposeSafe(system, objects, camera); }
        finally { --worldSelectionDepth; }
    }

    private void OnTargetKeybinds(TargetSystem* system)
    {
        KeybindIntent intent = default;
        var before = 0UL;
        var monitor = false;
        var escapeWhileEmpty = false;
        try
        {
            var input = Capture(system) ? UIInputData.Instance() : null;
            var mouse = worldSelection == null && MouseEdge(input, out _);
            intent = ReadIntent(system, input);
            if ((!intent.IsEmpty || mouse) && !IsManagedTargetWrite())
            {
                before = Id(system->GetHardTarget());
                escapeWhileEmpty = before == 0 && input != null && input->IsInputIdPressed(InputId.ESC) &&
                                   system->GetSoftTarget() == null;
                monitor = true;
            }
            else
                intent = default;
        }
        catch (Exception error)
        {
            Warn(error);
            keybinds.OriginalDisposeSafe(system);
            return;
        }

        var previous = keybindIntent;
        var previousObserved = observedInSetter;
        keybindIntent = intent;
        observedInSetter = false;
        try
        {
            keybinds.OriginalDisposeSafe(system);
            if (monitor && !observedInSetter)
            {
                try
                {
                    var target = system->GetHardTarget();
                    var after = Id(target);
                    if (after == before)
                    {
                        if (escapeWhileEmpty && system->GetSoftTarget() == null)
                            manualChanged(0);
                        return;
                    }

                    var frame = 0u;
                    var mouse = worldSelection == null && IsMouseSelection(system, target, UIInputData.Instance(), out frame);
                    if (intent.Matches(after, before) || mouse)
                    {
                        if (mouse)
                            usedMouseFrame = frame;
                        manualChanged(after);
                    }
                }
                catch (Exception error) { Warn(error); }
            }
        }
        finally
        {
            keybindIntent = previous;
            observedInSetter = previousObserved;
        }
    }

    private bool OnSetTarget(TargetSystem* system, GameObject* target, bool ignoreMode, bool a4, int a5)
    {
        var manual = false;
        var mouse = false;
        var frame = 0u;
        var requested = 0UL;
        var borrower = TargetBorrower.None;
        try
        {
            if (!disposed && automationPaused?.Invoke() == true && system != null && system == TargetSystem.Instance() &&
                target != system->GetHardTarget() && IsAutomaticTargetWrite())
                return false;
            if (Capture(system))
            {
                requested = Id(target);
                var current = Id(system->GetHardTarget());
                var nativeClick = requested != 0 && (worldSelectionDepth > 0 || targetListDepth > 0);
                mouse = !nativeClick && worldSelection == null &&
                        IsMouseSelection(system, target, UIInputData.Instance(), out frame);
                manual = (nativeClick || mouse || keybindIntent.Matches(requested, current)) && !IsManagedTargetWrite();
                if (!allowChange(requested, manual) &&
                    !(requested == 0 && current != 0 && canAcceptNativeClear?.Invoke() == true &&
                      !IsManagedTargetWrite() && !IsAutomaticTargetWrite()))
                {
                    try { borrower = FindActiveBorrower(); }
                    catch (Exception error) { Warn(error); return false; }
                    if (borrower == TargetBorrower.None)
                        return false;
                }
            }
        }
        catch (Exception error) { Warn(error); }

        var result = setter.OriginalDisposeSafe(system, target, ignoreMode, a4, a5);
        if (manual || borrower != TargetBorrower.None)
        {
            try
            {
                if (Id(system->GetHardTarget()) == requested)
                {
                    if (manual)
                    {
                        observedInSetter = true;
                        if (targetListDepth > 0)
                            observedInListSetter = true;
                        if (mouse)
                            usedMouseFrame = frame;
                        manualChanged(requested);
                    }
                    else
                        borrowedChanged?.Invoke(borrower, requested);
                }
            }
            catch (Exception error) { Warn(error); }
        }
        return result;
    }

    private static KeybindIntent ReadIntent(TargetSystem* system, UIInputData* input)
    {
        if (input == null)
            return default;
        var intent = Intent.None;
        foreach (var binding in SelectionInputs)
            if (input->IsInputIdPressed(binding))
            {
                intent = Intent.Select;
                break;
            }
        if (ClearPressed(input))
            intent |= Intent.Clear;
        var softTarget = input->IsInputIdPressed(InputId.PAD_OK) ? Id(system->GetSoftTarget()) : 0;
        return new(intent, softTarget);
    }

    internal static bool ClearPressed() => ClearPressed(UIInputData.Instance());

    private static bool ClearPressed(UIInputData* input) => input != null &&
        (input->IsInputIdPressed(InputId.CANCEL) || input->IsInputIdPressed(InputId.PAD_CANCEL) ||
         input->IsInputIdPressed(InputId.ESC));

    private bool MouseEdge(UIInputData* input, out uint frame)
    {
        frame = 0;
        var game = ClientFramework.Instance();
        if (input == null || game == null ||
            !(input->CursorInputs.IsGameWindowFocused || game->CursorInputs.IsGameWindowFocused))
            return false;
        frame = game->FrameCounter;
        return usedMouseFrame != frame && ((Edges(input->CursorInputs) | Edges(input->UIFilteredCursorInputs) |
                                            Edges(game->CursorInputs)) & SelectButtons) != 0;
    }

    private static MouseButtonFlags Edges(CursorInputData input) =>
        input.MouseButtonPressedFlags | input.MouseButtonReleasedFlags;

    private bool IsMouseSelection(TargetSystem* system, GameObject* target, UIInputData* input, out uint frame) =>
        MouseEdge(input, out frame) && target != null &&
        (target == system->MouseOverTarget || target == system->MouseOverNameplateTarget);

    private static bool IsTargetListInput(AddonArgs args) => args is AddonReceiveEventArgs receive &&
        (AtkEventType)receive.AtkEventType is AtkEventType.MouseDown or AtkEventType.MouseUp or AtkEventType.MouseClick or
            AtkEventType.ButtonPress or AtkEventType.ButtonRelease or AtkEventType.ButtonClick or
            AtkEventType.ListItemClick or AtkEventType.ListItemSelect or AtkEventType.InputReceived;

    private void BeginTargetListEvent(AddonEvent _, AddonArgs args)
    {
        try
        {
            var system = TargetSystem.Instance();
            if (!IsTargetListInput(args) || !Capture(system))
                return;
            if (targetListDepth == 0)
            {
                targetBeforeListEvent = Id(system->GetHardTarget());
                observedInListSetter = false;
            }
            ++targetListDepth;
        }
        catch (Exception error) { Warn(error); }
    }

    private void EndTargetListEvent(AddonEvent _, AddonArgs args)
    {
        if (!IsTargetListInput(args) || targetListDepth == 0 || --targetListDepth != 0 || observedInListSetter)
            return;
        try
        {
            var system = TargetSystem.Instance();
            if (!Capture(system))
                return;
            var after = Id(system->GetHardTarget());
            if (after != 0 && after != targetBeforeListEvent)
                manualChanged(after);
        }
        catch (Exception error) { Warn(error); }
    }

    private static bool IsManagedTargetWrite()
    {
        var stack = new StackTrace(fNeedFileInfo: false);
        for (var index = 0; index < stack.FrameCount; index++)
        {
            var method = stack.GetFrame(index)?.GetMethod();
            var type = method?.DeclaringType;
            if (type == null || type == typeof(ManualTargetInput))
                continue;
            // Framework and addon detours can be below native game input. A plugin frame alone does not identify a write.
            if ((type == typeof(TargetSystem) && method!.Name is nameof(TargetSystem.SetHardTarget) or nameof(TargetSystem.HandleTargetingKeybinds)) ||
                (type.FullName == "Dalamud.Game.ClientState.Objects.TargetManager" && method!.Name == "set_Target") ||
                type == typeof(TargetPriorityModule))
                return true;
        }
        return false;
    }

    private TargetBorrower FindActiveBorrower()
    {
        if (pluginInterface == null || canBorrow == null) return TargetBorrower.None;
        var lifestreamActive = canBorrow(TargetBorrower.Lifestream);
        var questActive = canBorrow(TargetBorrower.Questionable);
        if (!lifestreamActive && !questActive) return TargetBorrower.None;

        foreach (var frame in new StackTrace(false).GetFrames())
        {
            var type = frame.GetMethod()?.DeclaringType;
            if (type == null) continue;
            if (ResolveBorrower(pluginInterface, type.Assembly, lifestreamActive, questActive) is { } owner)
                return owner;
        }
        return TargetBorrower.None;
    }

    // Null skips unrelated frames. An inactive or stale borrower is a hard stop, even
    // when the other plugin happens to be busy farther down the same call stack.
    private static TargetBorrower? ResolveBorrower(IDalamudPluginInterface pi, Assembly caller,
        bool lifestreamActive, bool questActive)
    {
        var name = caller.GetName().Name;
        var owner = name switch
        {
            "Lifestream" => lifestreamActive ? TargetBorrower.Lifestream : TargetBorrower.None,
            "Questionable" => questActive ? TargetBorrower.Questionable : TargetBorrower.None,
            _ => (TargetBorrower?)null,
        };
        if (owner is null or TargetBorrower.None) return owner;

        // Dalamud resolves by the actual load context, including after an in-game update.
        return pi.GetPlugin(caller) is { IsLoaded: true } plugin && plugin.InternalName == name
            ? owner : TargetBorrower.None;
    }

    private static bool IsAutomaticTargetWrite()
    {
        foreach (var frame in new StackTrace(false).GetFrames())
        {
            var method = frame.GetMethod();
            var type = method?.DeclaringType;
            if (type?.FullName is not { } name) continue;
            switch (type.Assembly.GetName().Name)
            {
                case "WrathCombo" when name.StartsWith("WrathCombo.AutoRotation.AutoRotationController", StringComparison.Ordinal):
                case "AutoDuty" when name.StartsWith("AutoDuty.Managers.ActionsManager+", StringComparison.Ordinal):
                case "AutoDuty" when name == "AutoDuty.AutoDuty" && method!.Name is "StageAction" or "StageWaitingForCombat":
                case "Questionable" when name == "Questionable.Controller.CombatController":
                    return true;
            }
        }
        return false;
    }

    private void Warn(Exception error)
    {
        var now = Environment.TickCount64;
        if (now < nextWarning)
            return;
        nextWarning = now + 10_000;
        log.Warning(error, "手动目标优先无法确认本次目标操作。");
    }

    public void Dispose()
    {
        disposed = true;
        lifecycle.UnregisterListener(BeginTargetListEvent, EndTargetListEvent);
        worldSelection?.Dispose();
        keybinds.Dispose();
        setter.Dispose();
    }
}
