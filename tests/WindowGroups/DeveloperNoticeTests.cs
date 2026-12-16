using System.Reflection;
using Newtonsoft.Json;

internal static unsafe partial class Program
{
    static void TestDeveloperModeNotice(Assembly dal)
    {
        const string notice = "启用了开发者模式。若非刻意为之，请及时关闭，避免蒙受损失。";
        const string key = "HideDeveloperModeNotice";
        Type Game(string name) => dal.GetType("Dalamud.Game." + name, true)!;
        var chatType = dal.GetType("Dalamud.Plugin.Services.IChatGui", true)!;
        var handleable = Game("Chat.IHandleableChatMessage");
        var kind = Game("Text.XivChatType");
        var ro = Game("Chat.IChatMessage").GetProperty("OriginalMessage")!.PropertyType;
        var configuration = kit.GetType("LocalToolkit.Configuration", true)!;
        var old = JsonConvert.DeserializeObject("""{"Version":18,"SkipStartupScreens":false}""", configuration)!;
        Check(Read(old, key) is false && Read(Activator.CreateInstance(configuration)!, key) is false,
            "the notice is visible unless the user opted in");
        object? saved = null;
        var prefs = kit.GetType("LocalToolkit.ToolboxPreferences", true)!.GetConstructors(B).Single()
            .Invoke([old, (Action<object>)(next => saved = next)]);
        Delegate? handler = null;
        var chat = RestoreProxy.CreateService(chatType, (name, args) =>
        {
            if (name == "add_CheckMessageHandled") handler = Delegate.Combine(handler, (Delegate)args[0]!);
            if (name == "remove_CheckMessageHandled") handler = Delegate.Remove(handler, (Delegate)args[0]!);
            return null;
        });

        // Build the CN welcome notice with API 15's own link, color and
        // terminator encoding. Only the event source and sink are simulated.
        object Message(string text, string? source = "Dalamud", uint command = 42)
        {
            dynamic builder = Activator.CreateInstance(Game("Text.SeStringHandling.SeStringBuilder"), true)!;
            builder.AddText(text).AddUiForeground((ushort)500).AddText("  [");
            if (source != null)
            {
                var link = Activator.CreateInstance(Game("Text.SeStringHandling.Payloads.DalamudLinkPayload"), true)!;
                Write(link, "Plugin", source);
                Write(link, "CommandId", command);
                builder.Add((dynamic)link);
            }
            builder.AddText("配置");
            if (source != null)
                builder.Add((dynamic)Game("Text.SeStringHandling.Payloads.RawPayload").GetProperty("LinkTerminator")!.GetValue(null)!);
            builder.AddText("]").AddUiForegroundOff();
            byte[] bytes = builder.Encode();
            return Activator.CreateInstance(ro, [bytes])!;
        }
        bool Suppressed(object text, string channel = "Notice", string sender = "", bool handled = false)
        {
            var calls = 0;
            var message = RestoreProxy.CreateService(handleable, (name, _) =>
            {
                if (name == "PreventOriginal") ++calls;
                return name switch
                {
                    "get_IsHandled" => handled,
                    "get_LogKind" => Enum.Parse(kind, channel),
                    "get_OriginalSender" => Activator.CreateInstance(ro, [sender]),
                    "get_OriginalMessage" => text,
                    _ => null
                };
            });
            handler!.DynamicInvoke(message);
            return calls == 1;
        }
        var ctor = kit.GetType("LocalToolkit.DeveloperModeNotice", true)!.GetConstructors(B).Single();
        using (var module = (IDisposable)ctor.Invoke([chat, prefs]))
        {
            var welcome = Message(notice);
            Check(handler != null && !Suppressed(welcome), "disabled filter passes the original notice");
            Write(old, key, true);
            Check(Suppressed(welcome) && Suppressed(Message(notice, command: 1)),
                "exact CN notice from Dalamud matches independent of assigned link ID");
            Check(!Suppressed(welcome, "Say") && !Suppressed(welcome, sender: "Player") &&
                !Suppressed(welcome, handled: true), "chat, nonempty senders and handled notices are untouched");
            Check(!Suppressed(Message(notice, null)) && !Suppressed(Message(notice, "AnotherPlugin")) &&
                !Suppressed(Message("成功更新了 Dalamud。")) && !Suppressed(Message(notice + "其他警告")),
                "unlinked text, third-party links, updates and extra warnings are retained");
            var set = configuration.GetProperty(key)!.SetMethod!;
            var change = new Action<object>(c => set.Invoke(c, [true]));
            prefs.GetType().GetMethod("Update", B)!.Invoke(prefs, [change]);
            var roundTrip = JsonConvert.DeserializeObject(JsonConvert.SerializeObject(saved), configuration)!;
            Check(Read(roundTrip, key) is true && Read(roundTrip, "SkipStartupScreens") is false,
                "notice setting persists independently of startup automation");
            prefs.GetType().GetMethod("Update", B)!.Invoke(prefs, [new Action<object>(c => Write(c, key, false))]);
            Check(!Suppressed(welcome), "turning the filter off immediately restores the next notice");
        }
        Check(handler == null, "unload removes the chat handler");
    }
}
