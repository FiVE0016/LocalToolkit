using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Dalamud.Bindings.ImGui;

internal static unsafe partial class Program
{
    static void TestToolboxHelp()
    {
        const BindingFlags fields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var help = kit.GetType("LocalToolkit.ToolboxHelp", true)!;
        var topicType = kit.GetType("LocalToolkit.HelpTopic", true)!;
        var dictionaryType = typeof(Dictionary<,>).MakeGenericType(typeof(string), topicType);
        var declared = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        var translationIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in kit.GetTypes().SelectMany(t => t.GetFields(fields)))
        {
            var name = $"{field.DeclaringType!.Name}.{field.Name}";
            if (field.FieldType == topicType)
                declared.Add(field.GetValue(null)!, name);
            if (field.FieldType != dictionaryType) continue;
            foreach (DictionaryEntry entry in (IDictionary)field.GetValue(null)!)
            {
                declared.Add(entry.Value!, $"{name}[{entry.Key}]");
                if (field.Name == "TranslationOptions") translationIds.Add((string)entry.Key);
            }
        }

        // Only subscribe to an inert framework. No translation adapter is loaded or updated.
        var ctor = kit.GetType("LocalToolkit.PluginTranslationManager", true)!.GetConstructors(B).Single();
        var framework = RestoreProxy.CreateService(ctor.GetParameters()[3].ParameterType, null);
        using (var manager = (IDisposable)ctor.Invoke([null, null, null, framework, null]))
        {
            var ids = ((Array)Read(manager, "entries")!).Cast<object>()
                .Where(e => Read(e, "Category")!.ToString() is "Interface" or "Supplement")
                .Select(e => (string)Read(e, "Id")!).ToArray();
            Check(ids.Length > 0 && translationIds.SetEquals(ids),
                $"translation help keys match all {ids.Length} active options: {string.Join(", ", ids)}");
        }

        var sections = new HashSet<string>();
        var titles = new HashSet<string>();
        var registered = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var text = new List<string>();
        foreach (ITuple section in (Array)help.GetField("Sections", fields)!.GetValue(null)!)
        {
            var category = (string)section[0]!;
            var topics = (object[])section[1]!;
            if (string.IsNullOrWhiteSpace(category) || !sections.Add(category) || topics.Length == 0)
                throw new Exception($"Empty or repeated help section: {category}");
            foreach (var topic in topics)
            {
                var title = (string)Read(topic, "Title")!;
                var steps = (string[])Read(topic, "Steps")!;
                if (!declared.ContainsKey(topic) || !registered.Add(topic) || !titles.Add(title))
                    throw new Exception($"Unexpected or repeated topic in {category}: {title}");
                string[] body = [title, (string)Read(topic, "Purpose")!, .. steps];
                if (steps.Length == 0 || body.Any(string.IsNullOrWhiteSpace))
                    throw new Exception($"Incomplete help for {declared[topic]}");
                text.AddRange(body);
                if (Read(topic, "Scope") is string scope) text.Add(scope);
                if (Read(topic, "Commands") is string[] commands) text.AddRange(commands);
            }
        }
        var missing = declared.Where(p => !registered.Contains(p.Key)).Select(p => p.Value).ToArray();
        Check(sections.Count > 0 && missing.Length == 0 && !text.Any(string.IsNullOrWhiteSpace),
            $"{registered.Count} complete, unique help topics in {sections.Count} sections. Missing: [{string.Join(", ", missing)}]");
        TestManual(help.GetMethod("DrawManual", fields)!, sections, text);
        TestInlineHelp(help.GetMethod("Inline", fields)!, registered);
    }

    static void TestManual(MethodInfo manual, HashSet<string> sections, List<string> text)
    {
        // Expand all sections in the synthetic child and collect the actual ImGui text in memory.
        ImGuiWindowPtr child = default;
        var rendered = "";
        for (var pass = 0; pass < 2; pass++)
        {
            ImGui.NewFrame();
            ImGui.SetNextWindowSize(new(760, 640));
            ImGui.Begin("Help manual");
            if (pass == 1)
            {
                foreach (var section in sections) child.StateStorage.SetInt(child.GetID(section), 1);
                ImGuiP.LogToBuffer(4);
            }
            manual.Invoke(null, null);
            var children = ImGuiP.GetCurrentWindow().DC.ChildWindows;
            if (children.Size == 0 || !Active(children[0])) throw new Exception("Missing manual child window");
            child = children[0];
            if (pass == 1)
            {
                rendered = Encoding.UTF8.GetString(ImGui.GetCurrentContext().LogBuffer.Buf.AsSpan());
                ImGui.LogFinish();
            }
            ImGui.End();
            ImGui.EndFrame();
        }
        var missing = sections.Concat(text).FirstOrDefault(line => !rendered.Contains(line, StringComparison.Ordinal));
        Check(missing == null, $"manual renders all headings, steps, scope and commands. First missing: [{missing}]");
    }

    static void TestInlineHelp(MethodInfo inline, HashSet<object> topics)
    {
        var io = ImGui.GetIO();
        var ids = new HashSet<uint>();
        foreach (var topic in topics)
        {
            var title = (string)Read(topic, "Title")!;
            Vector2 center = default;
            uint id = 0;
            void Draw()
            {
                ImGui.NewFrame();
                ImGui.SetNextWindowSize(new(640, 320));
                ImGui.Begin("Inline help");
                ImGui.TextUnformatted("Option");
                inline.Invoke(null, [topic]);
                center = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
                id = ImGui.GetCurrentContext().LastItemData.ID;
                ImGui.End();
                ImGui.EndFrame();
            }
            Draw();
            if (id == 0 || !ids.Add(id)) throw new Exception("Missing or duplicate help button: " + title);
            io.AddMousePosEvent(center.X, center.Y); Draw();
            io.AddMouseButtonEvent(0, true); Draw();
            io.AddMouseButtonEvent(0, false); Draw(); Draw();
            var stack = ImGui.GetCurrentContext().OpenPopupStack;
            if (stack.Size != 1 || !Active(stack[0].Window) || stack[0].Window->ContentSize.Y < ImGui.GetFontSize() * 3)
                throw new Exception("Question mark failed to open help: " + title);
            io.AddMousePosEvent(10, 10); Draw();
            io.AddMouseButtonEvent(0, true); Draw();
            io.AddMouseButtonEvent(0, false); Draw();
            if (ImGui.GetCurrentContext().OpenPopupStack.Size != 0)
                throw new Exception("Outside click failed to close help: " + title);
        }
        Check(ids.Count == topics.Count, $"all {ids.Count} inline buttons have distinct IDs, open on click and close on outside click");

        ImGui.NewFrame();
        ImGui.SetNextWindowSize(new(320, 200));
        ImGui.Begin("Narrow help");
        var start = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetFrameHeight()));
        var bottom = ImGui.GetItemRectMax().Y;
        inline.Invoke(null, [topics.First()]);
        var button = ImGui.GetItemRectMin();
        Check(button.X == start.X && button.Y >= bottom && ImGui.IsItemVisible(),
            "question mark wraps below a full-width option");
        ImGui.End();
        ImGui.EndFrame();
    }
}
