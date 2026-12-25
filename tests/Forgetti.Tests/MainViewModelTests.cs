using System;
using System.IO;
using System.Text;
using Forgetti.Revit;
using Xunit;

namespace Forgetti.Tests;

/// <summary>
/// The window's logic, against temporary Revit.ini files handed in through the discovery seam.
/// The real files under %AppData% are never scanned, read or written.
/// </summary>
public sealed class MainViewModelTests : IDisposable
{
    private const string Sample =
        "[Revit.ini]\r\n" +
        "[Recent File List]\r\n" +
        "File1=C:\\Projects\\Tower.rvt\r\n" +
        "File2=C:\\Projects\\Hospital.rvt\r\n";

    private static readonly Encoding RevitEncoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "forgetti-tests-" + Guid.NewGuid().ToString("N"));

    public MainViewModelTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>
    /// A restore while Revit is open is overwritten when Revit exits, so Undo has to wait like
    /// Forget does. The button stays visible, because its Visibility is bound to CanUndo.
    /// </summary>
    [Fact]
    public void Undo_is_disabled_but_still_offered_while_revit_is_running()
    {
        string path = WriteIni(Sample);
        bool running = false;
        MainViewModel viewModel = new(() => running, () => new RevitInstall[] { new("Revit 2026", path) });

        viewModel.ForgetCommand.Execute(null);
        Assert.Equal(0, RecentFileList.Count(path));
        Assert.True(viewModel.UndoCommand.CanExecute(null));

        running = true;
        viewModel.RefreshRevitState();
        Assert.False(viewModel.UndoCommand.CanExecute(null));
        Assert.True(viewModel.CanUndo);

        running = false;
        viewModel.RefreshRevitState();
        Assert.True(viewModel.UndoCommand.CanExecute(null));
    }

    private string WriteIni(string text)
    {
        string path = Path.Combine(_folder, "Revit.ini");
        File.WriteAllText(path, text, RevitEncoding);
        return path;
    }
}
