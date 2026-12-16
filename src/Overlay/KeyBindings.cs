using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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

    public string Page(string? error = null, int? bindRequest = null) => json.Serialize(new {
        keys = Actions.Select(a => new { id = a.Cmd, key = current[a.Cmd], defaultKey = a.Key, text = a.Text }), error, bindRequest
    });

    static void Write(string path, byte[] content)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".new";
        try
        {
            System.IO.File.WriteAllBytes(tmp, content);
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
                    if (change == null || change.Key == null || !Allowed.IsMatch(change.Key) || !Actions.Any(a => a.Cmd == change.Cmd))
                        throw new InvalidDataException();
                    foreach (var a in Actions)
                        if (change.Key.Length != 0 && string.Equals(next[a.Cmd], change.Key, StringComparison.OrdinalIgnoreCase)) next[a.Cmd] = "";
                    next[change.Cmd] = change.Key;
                }
            }
            if (next.TryGetValue("fm_menu", out var menu) && (string.IsNullOrEmpty(menu)
                || Actions.Any(a => a.Cmd != "fm_menu" && next[a.Cmd].Equals(menu, StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException("Сначала назначьте другую клавишу для меню FakeDemo.");
            var changed = Actions.Where(a => current[a.Cmd] != next[a.Cmd]).ToArray();
            if (changed.Length == 0) return false;
            var active = Actions.Where(a => next[a.Cmd] != "").ToArray();
            string Bind(Entry a) => $"bind \"{next[a.Cmd]}\" \"{a.Cmd}\"";
            var restore = System.IO.File.ReadAllLines(Path.Combine(Cfg, "fd_unfake.cfg"));
            string Restore(string key) => restore.FirstOrDefault(l =>
                l.StartsWith($"bind \"{key}\" ", StringComparison.OrdinalIgnoreCase)) ?? $"unbind \"{key}\"";
            // Install new assignments before releasing the old menu key.
            var commands = changed.Where(a => next[a.Cmd] != "")
                .OrderBy(a => a.Cmd == "fm_menu" ? 0 : 1).Select(Bind).ToList();
            foreach (var a in changed)
            {
                var old = current[a.Cmd];
                if (old == "" || active.Any(b => next[b.Cmd].Equals(old, StringComparison.OrdinalIgnoreCase))) continue;
                commands.Add(Restore(old));
            }

            var writes = new List<(string Path, string Content, byte[]? Original)>();
            void Prepare(string path, string content) =>
                writes.Add((path, content, System.IO.File.Exists(path) ? System.IO.File.ReadAllBytes(path) : null));
            void PrepareCfg(string name, string marker, IEnumerable<string> lines)
            {
                var path = Path.Combine(Cfg, name);
                var text = System.IO.File.ReadAllText(path);
                int start = text.IndexOf(marker, StringComparison.Ordinal);
                int end = text.IndexOf("//END_" + marker.Substring(2), StringComparison.Ordinal);
                if (start < 0 || end < start) throw new InvalidDataException();
                Prepare(path, text.Substring(0, start + marker.Length) + "\r\n" + string.Join("\r\n", lines) + "\r\n" + text.Substring(end));
            }
            PrepareCfg("fd_user.cfg", "//FD_BINDS", active.Select(Bind));
            PrepareCfg("fd_help.cfg", "//FD_HELP", active.Select(a => $"echo \"  {next[a.Cmd].ToUpperInvariant(),-11} {a.Help}\""));
            if (edit != null) Prepare(File, json.Serialize(next));
            int written = 0;
            bool attemptedLive = false;
            try
            {
                foreach (var w in writes) { Write(w.Path, Encoding.UTF8.GetBytes(w.Content)); written++; }
                attemptedLive = true;
                foreach (var command in commands) send(command);
            }
            catch (Exception original)
            {
                var errors = new List<Exception>();
                for (int i = written - 1; i >= 0; i--)
                {
                    var w = writes[i];
                    try
                    {
                        if (w.Original == null) System.IO.File.Delete(w.Path);
                        else Write(w.Path, w.Original);
                    }
                    catch (Exception ex) { errors.Add(ex); }
                }
                if (attemptedLive)
                {
                    var oldActive = Actions.Where(a => current[a.Cmd] != "").ToArray();
                    try
                    {
                        foreach (var a in changed.OrderBy(a => a.Cmd == "fm_menu" ? 0 : 1))
                            if (current[a.Cmd] != "") send($"bind \"{current[a.Cmd]}\" \"{a.Cmd}\"");
                        foreach (var a in changed)
                            if (next[a.Cmd] != "" && !oldActive.Any(b => current[b.Cmd].Equals(next[a.Cmd], StringComparison.OrdinalIgnoreCase)))
                                send(Restore(next[a.Cmd]));
                    }
                    catch (Exception ex) { errors.Add(ex); }
                }
                if (errors.Count != 0)
                    throw new IOException("Синхронизация прервалась, откат не подтверждён. Перезапустите FakeDemo перед следующей правкой.", new AggregateException(new[] { original }.Concat(errors)));
                throw;
            }
            current = next;
            return true;
        }
        finally { gate.ReleaseMutex(); }
    }
}
