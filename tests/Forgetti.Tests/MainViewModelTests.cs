using System;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Threading;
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

    /// <summary>Long enough for any pump or STA test to finish; short enough that a hang fails fast.</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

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
    /// The window polls Revit on a timer, with no user input, and WPF only re-queries commands on
    /// input. The Forget button has to follow Revit opening and closing anyway.
    /// </summary>
    [Fact]
    public void Forget_button_follows_revit_without_user_input()
    {
        string path = WriteIni(Sample);

        RunOnSta(() =>
        {
            bool running = true;
            MainViewModel viewModel = new(() => running, () => new RevitInstall[] { new("Revit 2026", path) });
            Button button = new() { Command = viewModel.ForgetCommand };
            PumpUntilIdle();
            Assert.False(button.IsEnabled);

            running = false;
            viewModel.RefreshRevitState();
            PumpUntilIdle();
            Assert.True(button.IsEnabled);

            running = true;
            viewModel.RefreshRevitState();
            PumpUntilIdle();
            Assert.False(button.IsEnabled);
        });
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

    /// <summary>
    /// Runs the dispatcher until everything queued above idle priority has run, which includes
    /// the Background-priority requery that CommandManager posts. Fails rather than hangs.
    /// </summary>
    private static void PumpUntilIdle()
    {
        DispatcherFrame frame = new();
        bool timedOut = false;
        DispatcherTimer guard = new(DispatcherPriority.Normal) { Interval = WaitLimit };
        guard.Tick += (sender, args) =>
        {
            timedOut = true;
            frame.Continue = false;
        };
        guard.Start();

        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        guard.Stop();

        Assert.False(timedOut, "The dispatcher never went idle.");
    }

    /// <summary>WPF controls and the dispatcher need an STA thread; xunit's are MTA.</summary>
    private static void RunOnSta(Action action)
    {
        Exception? error = null;
        Thread thread = new(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();

        Assert.True(thread.Join(WaitLimit + WaitLimit), "The STA test thread did not finish.");

        if (error is not null)
        {
            // Rethrown as is, so an assertion on the STA thread reports like any other.
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }
}
