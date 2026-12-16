namespace FakeMimicApi;

public static class TakeStorage
{
    // Same lock as Windows launcher. Folder renames and all journal writers must cooperate.
    public const string LockName = @"Local\FakeDemo.TakeStorage.v1";

    public static bool SafeDemo(string name) =>
        StorageFiles.SafeName(name) && name.All(c => char.IsLetterOrDigit(c) || c is '_' or '-');

    public static T Locked<T>(Func<T> action)
    {
        using var mutex = new Mutex(false, LockName);
        bool held = false;
        try
        {
            try { held = mutex.WaitOne(TimeSpan.FromSeconds(2)); }
            catch (AbandonedMutexException) { held = true; }
            if (!held) throw new IOException("Demo journal is busy; try again.");
            return action();
        }
        finally { if (held) mutex.ReleaseMutex(); }
    }

    public static string? FindDemo(string game, string demo)
    {
        if (!SafeDemo(demo)) return null;
        foreach (var dir in new[] { Path.Combine(game, "csgo"), game })
        {
            var file = Path.Combine(dir, demo + ".dem");
            if (File.Exists(file)) return Path.GetFullPath(file);
        }
        return null;
    }
}
