using System.Runtime.InteropServices;
using Shrinkvert.Core;
using Microsoft.Win32;

namespace Shrinkvert.App;

static partial class ExplorerMenu
{
    const string Root = @"Software\Classes\SystemFileAssociations";
    const string VerbPrefix = "Shrinkvert.";
    const string ConvertVerb = VerbPrefix + "1.Convert";
    const string CompressVerb = VerbPrefix + "2.Compress";
    const int SeparatorBefore = 0x20;

    public static bool IsRegistered
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{Root}\.mp4\shell\{ConvertVerb}");
            return key is not null;
        }
    }

    public static void Register(string executable)
    {
        RemoveEntries();
        foreach (var extension in Formats.InputExtensions)
        {
            var sample = "file" + extension;
            using var shell = Registry.CurrentUser.CreateSubKey($@"{Root}\{extension}\shell");
            AddMenu(shell, ConvertVerb, "Convert to", executable,
                [.. Formats.CommonTargets(sample).Select(f => (f.Name, $"convert {f.Id}"))], ("More…", "pick-format"));
            AddMenu(shell, CompressVerb, "Compress to", executable,
                [.. Formats.SizePresets(Formats.KindOf(sample)!.Value).Select(b => (FileSize.Format(b), $"compress {b}"))],
                ("Custom…", "pick-size"));
        }
        NotifyShell();
    }

    public static void Unregister()
    {
        RemoveEntries();
        NotifyShell();
    }

    static void AddMenu(RegistryKey shell, string verb, string title, string executable,
        (string Title, string Arguments)[] items, (string Title, string Arguments) last)
    {
        using var menu = shell.CreateSubKey(verb);
        menu.SetValue("MUIVerb", title);
        menu.SetValue("Icon", $"\"{executable}\",0");
        menu.SetValue("SubCommands", "");
        AllowLargeSelections(menu);

        for (var i = 0; i <= items.Length; i++)
        {
            var (itemTitle, arguments) = i < items.Length ? items[i] : last;
            // Explorer sorts entries by key name.
            using var item = menu.CreateSubKey($@"shell\{i:00}");
            item.SetValue("MUIVerb", itemTitle);
            AllowLargeSelections(item);
            if (i == items.Length) item.SetValue("CommandFlags", SeparatorBefore, RegistryValueKind.DWord);
            using var command = item.CreateSubKey("command");
            command.SetValue("", $"\"{executable}\" {arguments} \"%1\"");
        }
    }

    // Without this value Explorer hides the entry when more than 15 files are selected.
    static void AllowLargeSelections(RegistryKey key) => key.SetValue("MultiSelectModel", "Player");

    static void RemoveEntries()
    {
        using var root = Registry.CurrentUser.OpenSubKey(Root, writable: true);
        if (root is null) return;
        foreach (var extension in root.GetSubKeyNames())
        {
            using (var shell = root.OpenSubKey($@"{extension}\shell", writable: true))
            {
                if (shell is null) continue;
                var own = shell.GetSubKeyNames().Where(n => n.StartsWith(VerbPrefix)).ToList();
                if (own.Count == 0) continue;
                own.ForEach(n => shell.DeleteSubKeyTree(n));
            }
            DeleteIfEmpty(root, $@"{extension}\shell");
            DeleteIfEmpty(root, extension);
        }
    }

    static void DeleteIfEmpty(RegistryKey root, string name)
    {
        using (var key = root.OpenSubKey(name))
            if (key is null || key.SubKeyCount > 0 || key.ValueCount > 0) return;
        root.DeleteSubKey(name);
    }

    static void NotifyShell()
    {
        const int associationsChanged = 0x08000000;
        SHChangeNotify(associationsChanged, 0, 0, 0);
    }

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);
}
