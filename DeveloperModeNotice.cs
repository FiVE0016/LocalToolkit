using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;

namespace LocalToolkit;

// CN API 15 sends this as a separate welcome notice. The settings link
// belongs to Dalamud and its command number is assigned at runtime.
internal sealed class DeveloperModeNotice : IDisposable
{
    private const string Text = "启用了开发者模式。若非刻意为之，请及时关闭，避免蒙受损失。  [配置]";
    private readonly IChatGui chat;
    internal ToolboxPreferences Preferences { get; }

    internal DeveloperModeNotice(IChatGui chat, ToolboxPreferences preferences)
    {
        this.chat = chat;
        Preferences = preferences;
        chat.CheckMessageHandled += OnNotice;
    }

    private void OnNotice(IHandleableChatMessage message)
    {
        if (!Preferences.Current.HideDeveloperModeNotice || message.IsHandled ||
            message.LogKind != XivChatType.Notice || !message.OriginalSender.IsEmpty) return;

        var original = message.OriginalMessage;
        if (!original.Data.Span.StartsWith("启用了开发者模式。"u8) || original.ExtractText() != Text) return;
        if (SeString.Parse(original.Data.Span).Payloads.Any(p => p is DalamudLinkPayload { Plugin: "Dalamud" }))
            message.PreventOriginal();
    }

    public void Dispose() => chat.CheckMessageHandled -= OnNotice;
}
