using System.Text;

namespace FakeMimicApi;

// Prepare complete files beside their targets, then publish. Roll back earlier steps on an I/O failure.
// This is an in-process transaction, not a power-loss journal: surviving backups are never discarded on failed rollback.
public sealed class StorageFiles : IDisposable
{
    readonly List<string> temporary = new();
    readonly List<(string From, string To)> movedDirectories = new();
    bool committed;
    readonly List<(Action Apply, Action Undo)> steps = new();
    readonly HashSet<string> preserved = new(StringComparer.OrdinalIgnoreCase);
    bool closed;

    public static bool IsFailure(Exception ex) => ex is IOException or InvalidDataException or UnauthorizedAccessException;
    public static bool SafeName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 120 && name == name.Trim() &&
        name.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or ' ') &&
        !System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    static string Sibling(string path) => path + "." + Guid.NewGuid().ToString("N") + ".fdtmp";
    public static void Write(string path, Action<Stream> write, bool replace = true)
    {
        using var tx = new StorageFiles();
        tx.StageWrite(path, write, replace);
        tx.Commit();
    }

    public void StageText(string path, string value, bool replace = true) => StageWrite(path, stream =>
    {
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true);
        writer.Write(value);
    }, replace);

    public void StageWrite(string path, Action<Stream> write, bool replace = true)
    {
        var temp = Sibling(path);
        temporary.Add(temp);
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            write(stream);
            stream.Flush(flushToDisk: true);
        }
        var backup = Sibling(path);
        temporary.Add(backup);
        bool replaced = false;
        steps.Add((() =>
        {
            replaced = replace && File.Exists(path);
            if (replaced) File.Replace(temp, path, backup);
            else File.Move(temp, path);
        }, () =>
        {
            if (replaced)
            {
                preserved.Add(backup);
                File.Replace(backup, path, null);
                preserved.Remove(backup);
            }
            else File.Delete(path);
        }));
    }

    public void StageMove(string from, string to, bool directory = false)
    {
        void Move(string a, string b) { if (directory) Directory.Move(a, b); else File.Move(a, b); }
        steps.Add((() => Move(from, to), () => Move(to, from)));
        if (directory) movedDirectories.Add((from + Path.DirectorySeparatorChar, to + Path.DirectorySeparatorChar));
    }

    public void StageRemove(string path)
    {
        var backup = Sibling(path);
        temporary.Add(backup);
        steps.Add((() => File.Move(path, backup), () =>
        {
            preserved.Add(backup);
            File.Move(backup, path);
            preserved.Remove(backup);
        }));
    }

    public void Commit()
    {
        if (closed) throw new InvalidOperationException("Storage transaction already completed.");
        closed = true;
        int done = 0;
        try
        {
            for (; done < steps.Count; done++) steps[done].Apply();
            committed = true;
        }
        catch (Exception original)
        {
            var errors = new List<Exception>();
            while (done > 0) { try { steps[--done].Undo(); } catch (Exception ex) { errors.Add(ex); } }
            if (errors.Count != 0)
                throw new IOException("Storage rollback incomplete: " + string.Join("; ", errors.Select(e => e.Message)),
                    new AggregateException(errors.Prepend(original)));
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var original in temporary)
        {
            if (preserved.Contains(original)) continue;
            var path = original;
            if (committed)
                foreach (var (from, to) in movedDirectories)
                    if (path.StartsWith(from, StringComparison.OrdinalIgnoreCase)) path = to + path[from.Length..];
            try { File.Delete(path); } catch (Exception ex) when (IsFailure(ex)) { }
        }
    }
}
