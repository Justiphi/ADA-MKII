using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Enumeration;

namespace ADA_MKII_Companion;

/// <summary>
/// Finds and resolves files inside the folders the owner allowed. Paths go out as
/// "Documents/tax/2025.pdf" and come back the same way, so the server never learns
/// where a folder really is and cannot name anything outside one.
/// </summary>
public static class AllowedFiles
{
    private const int MaxResults = 20;

    /// <summary>Must stay under the server's wait for a result.</summary>
    private static readonly TimeSpan SearchLimit = TimeSpan.FromSeconds(8);

    /// <summary>
    /// The kinds of file that may be opened: things to look at or listen to. A
    /// list of what is allowed, because the list of what Windows will run when
    /// "opened" is long and grows. Web pages, shortcuts, archives and the older
    /// Office formats that can hide macros are left out on purpose.
    /// </summary>
    private static readonly HashSet<string> OpenableTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".csv", ".rtf", ".pdf", ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".odp",
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tif", ".tiff",
        ".mp3", ".m4a", ".wav", ".flac", ".ogg", ".aac", ".wma",
        ".mp4", ".mkv", ".mov", ".avi", ".webm", ".wmv", ".m4v",
    };

    /// <summary>Searches file names. <paramref name="Complete"/> is false if time or space ran out.</summary>
    public sealed record SearchResult(IReadOnlyList<string> Paths, bool Complete);

    public static SearchResult Find(IReadOnlyDictionary<string, string> folders, string query, CancellationToken cancellationToken)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var found = new List<string>();
        var elapsed = Stopwatch.StartNew();

        if (words.Length == 0)
        {
            return new SearchResult([], true);
        }

        foreach (var (name, root) in folders)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            var files = new FileSystemEnumerable<string>(
                root,
                (ref FileSystemEntry entry) => entry.ToFullPath(),
                new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
                })
            {
                // Returning every entry is what lets the time limit be checked in
                // a large folder where nothing matches.
                ShouldRecursePredicate = (ref FileSystemEntry entry) => !IsLink(ref entry),
            };

            foreach (var path in files)
            {
                if (cancellationToken.IsCancellationRequested || elapsed.Elapsed > SearchLimit)
                {
                    return new SearchResult(found, false);
                }

                var fileName = Path.GetFileName(path);

                if (!words.All(w => fileName.Contains(w, StringComparison.OrdinalIgnoreCase)) || Directory.Exists(path))
                {
                    continue;
                }

                if (found.Count == MaxResults)
                {
                    return new SearchResult(found, false);
                }

                found.Add($"{name}/{Path.GetRelativePath(root, path).Replace('\\', '/')}");
            }
        }

        return new SearchResult(found, true);
    }

    /// <summary>
    /// Turns a reported path back into a real one, or explains the refusal.
    /// </summary>
    public static bool TryResolve(
        IReadOnlyDictionary<string, string> folders,
        string reported,
        [NotNullWhen(true)] out string? path,
        [NotNullWhen(false)] out string? problem)
    {
        path = null;
        problem = "That file is not in a folder ADA is allowed to use.";

        var parts = reported.Split('/', '\\');

        // A colon can name another drive or a hidden stream inside a file.
        if (parts.Length < 2
            || parts.Skip(1).Any(p => p is "" or "." or ".." || p.Contains(':', StringComparison.Ordinal))
            || folders.FirstOrDefault(f => string.Equals(f.Key, parts[0], StringComparison.OrdinalIgnoreCase)) is not { Value: { } root })
        {
            return false;
        }

        if (!OpenableTypes.Contains(Path.GetExtension(parts[^1])))
        {
            problem = "ADA only opens documents, pictures, music and video, and that is some other kind of file.";
            return false;
        }

        var current = Path.GetFullPath(root);

        foreach (var part in parts.Skip(1))
        {
            current = Path.Combine(current, part);

            // A link inside an allowed folder may lead out of it.
            if (new FileInfo(current).LinkTarget is not null)
            {
                return false;
            }
        }

        if (!File.Exists(current))
        {
            problem = "That file is not there. It may have been moved or renamed.";
            return false;
        }

        path = current;
        problem = null;
        return true;
    }

    /// <summary>
    /// True for symbolic links and junctions only. OneDrive marks its folders
    /// with the same attribute, and skipping those would skip Documents itself
    /// on many PCs.
    /// </summary>
    private static bool IsLink(ref FileSystemEntry entry) =>
        entry.Attributes.HasFlag(FileAttributes.ReparsePoint)
        && new DirectoryInfo(entry.ToFullPath()).LinkTarget is not null;
}
