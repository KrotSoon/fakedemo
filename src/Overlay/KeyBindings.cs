using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

// The launcher supplies the catalogue, never the web page. Only known commands and
// physical key names can enter a bind line. keys.json may also be a legacy sparse map.
internal sealed class KeyBindings
{
    public sealed class Entry
    {
        public string Cmd { get; set; } = "";
        public string Key { get; set; } = "";
        public string Text { get; set; } = "";
        public string Help { get; set; } = "";
    }

    public string File { get; set; } = "";
    public string Cfg { get; set; } = "";
    public Entry[] Actions { get; set; } = Array.Empty<Entry>();
    readonly JavaScriptSerializer json = new();
    Dictionary<string, string> current = new();
    static readonly Regex Allowed = new(@"\A(?:[a-z0,.\-=\[\]'\\/]|F(?:[1-9]|1[0-2])|MOUSE[345]|ENTER|BACKSPACE|DEL|INS|HOME|END|PGUP|PGDN|TAB|SPACE|(?:LEFT|RIGHT|UP|DOWN)ARROW|R?(?:SHIFT|CTRL|ALT)|CAPSLOCK|PAUSE|SEMICOLON)?\z", RegexOptions.IgnoreCase);

    public static KeyBindings Load(string config)
    {
        var store = new JavaScriptSerializer().Deserialize<KeyBindings>(config);
        store.current = store.Read();
        return store;
    }

    Dictionary<string, string> Read()
    {
        var values = System.IO.File.Exists(File)
            ? json.Deserialize<Dictionary<string, string>>(System.IO.File.ReadAllText(File))
            : new Dictionary<string, string>();
        if (values == null) throw new InvalidDataException();
        foreach (var a in Actions)
        {
            if (!values.ContainsKey(a.Cmd)) values[a.Cmd] = a.Key;
            if (!Allowed.IsMatch(values[a.Cmd])) throw new InvalidDataException();
        }
        return values;
    }

    public string Page(string? error = null) => json.Serialize(new {
        keys = Actions.Select(a => new { id = a.Cmd, key = current[a.Cmd], defaultKey = a.Key, text = a.Text }), error
    });

    static void Write(string path, string content)
    {
        var tmp = path + ".new";
        try
        {
            System.IO.File.WriteAllText(tmp, content);
            if (System.IO.File.Exists(path)) System.IO.File.Replace(tmp, path, null);
            else System.IO.File.Move(tmp, path);
        }
        finally { System.IO.File.Delete(tmp); }
    }

    // Both edits and launcher notifications run on the overlay UI thread.
    public bool Sync(Action<string> send, string? edit = null)
    {
        using var gate = new Mutex(false, @"Local\FakeDemo.KeyBinds");
        try { if (!gate.WaitOne(1500)) throw new IOException(); }
        catch (AbandonedMutexException) { /* ownership transferred */ }
        try
        {
            var next = Read();
            if (edit != null)
            {
                if (Actions.Any(a => next[a.Cmd] != current[a.Cmd]))
                    throw new IOException("Bindings changed in launcher");
                if (edit == "reset-all")
                {
                    // Resolve swaps and removed defaults together, in one write.
                    foreach (var a in Actions) next[a.Cmd] = a.Key;
                }
                else
                {
                    var change = json.Deserialize<Entry>(edit);
                    if (!Allowed.IsMatch(change.Key) || !Actions.Any(a => a.Cmd == change.Cmd))
                        throw new InvalidDataException();
                    foreach (var a in Actions)
                        if (string.Equals(next[a.Cmd], change.Key, StringComparison.OrdinalIgnoreCase)) next[a.Cmd] = "";
                    next[change.Cmd] = change.Key;
                }
            }
            var changed = Actions.Where(a => current[a.Cmd] != next[a.Cmd]).ToArray();
            if (changed.Length == 0) return false;
            var active = Actions.Where(a => next[a.Cmd] != "").ToArray();
            string Bind(Entry a) => $"bind \"{next[a.Cmd]}\" \"{a.Cmd}\"";
            var restore = System.IO.File.ReadAllLines(Path.Combine(Cfg, "fd_unfake.cfg"));
            var commands = new List<string>();
            foreach (var a in changed)
            {
                var old = current[a.Cmd];
                if (old == "" || active.Any(b => next[b.Cmd].Equals(old, StringComparison.OrdinalIgnoreCase))) continue;
                commands.Add(restore.FirstOrDefault(l => l.StartsWith($"bind \"{old}\" ", StringComparison.OrdinalIgnoreCase))
                    ?? $"unbind \"{old}\"");
            }
            commands.AddRange(changed.Where(a => next[a.Cmd] != "").Select(Bind));
            // Preserve all other installed config lines, including version and digit aliases.
            void Update(string name, string marker, IEnumerable<string> lines)
            {
                var path = Path.Combine(Cfg, name);
                var text = System.IO.File.ReadAllText(path);
                int start = text.IndexOf(marker, StringComparison.Ordinal);
                int end = text.IndexOf("//END_" + marker.Substring(2), StringComparison.Ordinal);
                if (start < 0 || end < start) throw new InvalidDataException();
                Write(path, text.Substring(0, start + marker.Length) + "\r\n" + string.Join("\r\n", lines) + "\r\n" + text.Substring(end));
            }
            if (edit != null) Write(File, json.Serialize(next));
            Update("fd_user.cfg", "//FD_BINDS", active.Select(Bind));
            Update("fd_help.cfg", "//FD_HELP", active.Select(a => $"echo \"  {next[a.Cmd].ToUpperInvariant(),-11} {a.Help}\""));
            foreach (var command in commands) send(command);
            current = next;
            return true;
        }
        finally { gate.ReleaseMutex(); }
    }
}
