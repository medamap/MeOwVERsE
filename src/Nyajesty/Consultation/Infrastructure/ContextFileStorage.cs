using System.ComponentModel;
using System.Runtime.InteropServices;
using MeOwVERsE.Nyajesty.Consultation.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Infrastructure;

/// <summary>Immutable generations and an atomic symlink rename on the same filesystem.</summary>
internal sealed partial class ContextFileStorage(string workspace) : IContextStorage, IContextGenerationCollector
{
    private readonly string root = Path.GetFullPath(workspace);
    private string Target => Path.Combine(root, "ContextFiles");
    private string Generations => Path.Combine(root, ".context-generations");

    private FileStream Lock()
    {
        if (new DirectoryInfo(Generations).LinkTarget is not null ||
            new FileInfo(Path.Combine(Generations, ".lock")).LinkTarget is not null)
            throw new IOException("Context generation directory and lock must not be symbolic links.");
        Directory.CreateDirectory(Generations);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            try { return new FileStream(Path.Combine(Generations, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (DateTime.UtcNow < deadline) { Thread.Sleep(25); }
        }
    }

    public IDisposable BeginGeneration() => Lock();

    public void Publish(IReadOnlyDictionary<string, string> files)
    {
        if (Directory.Exists(Target) && new DirectoryInfo(Target).LinkTarget is null)
            throw new IOException("ContextFiles must be a generated directory link; an existing ordinary directory was preserved.");
        var id = Guid.NewGuid().ToString("N");
        var generation = Path.Combine(Generations, id);
        var stagedLink = Path.Combine(root, $".context-link-{id}");
        Directory.CreateDirectory(generation);
        var published = false;
        try
        {
            foreach (var (name, body) in files)
            {
                if (Path.GetFileName(name) != name) throw new IOException("Invalid context filename.");
                File.WriteAllText(Path.Combine(generation, name), body);
            }
            // A relative link keeps a relocated workspace readable. Never expose a partial directory.
            Directory.CreateSymbolicLink(stagedLink, Path.GetRelativePath(root, generation));
            AtomicReplace(stagedLink, Target);
            published = true;
        }
        finally
        {
            if (new DirectoryInfo(stagedLink).LinkTarget is not null) Directory.Delete(stagedLink);
            if (!published) Directory.Delete(generation, recursive: true);
        }
        // Keep prior generations: readers may still hold their resolved directory.
    }

    private static void AtomicReplace(string source, string target)
    {
        // File.Move rejects directory symlinks. Native rename replaces the link itself atomically.
        var succeeded = OperatingSystem.IsWindows() ? MoveFileEx(source, target, 1) : Rename(source, target) == 0;
        if (!succeeded) throw new IOException("Could not atomically publish ContextFiles.", new Win32Exception(Marshal.GetLastPInvokeError()));
    }

    [DllImport("libc", EntryPoint = "rename", SetLastError = true)]
    private static extern int Rename(string source, string target);

    [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string source, string target, int flags);

    public IReadOnlyDictionary<string, string> Read()
    {
        using var lease = Lock();
        var resolved = new DirectoryInfo(Target).ResolveLinkTarget(returnFinalTarget: true)
            ?? throw new IOException("ContextFiles has not been generated.");
        return Directory.GetFiles(resolved.FullName, "*.md").ToDictionary(path => Path.GetFileName(path), File.ReadAllText);
    }
}
