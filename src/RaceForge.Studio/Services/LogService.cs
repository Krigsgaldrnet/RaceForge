using System.Collections.ObjectModel;
using RaceForge.Studio.Models;

namespace RaceForge.Studio.Services;

public sealed class LogService
{
    private readonly object _gate = new();
    private string? _projectLogFile;

    public ObservableCollection<LogLine> Lines { get; } = [];

    public void SetProjectLog(string? projectDirectory)
    {
        lock (_gate)
        {
            _projectLogFile = string.IsNullOrWhiteSpace(projectDirectory)
                ? null
                : Path.Combine(projectDirectory, "Logs", "raceforge.log");
        }
        if (_projectLogFile is not null)
            Info($"Project log file: {_projectLogFile}");
    }

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message) => Write("ERROR", message);

    public void ClearView()
    {
        RunOnUi(() => Lines.Clear());
        Info("Console view cleared. The log file was not deleted.");
    }

    private void Write(string level, string message)
    {
        var line = new LogLine
        {
            Timestamp = DateTimeOffset.Now,
            Level = level,
            Message = message
        };
        var text = line.Display + Environment.NewLine;
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.LogDirectory);
                File.AppendAllText(AppPaths.LogFile, text);
            }
            catch
            {
                // The console still receives the line if the disk write fails.
            }

            if (_projectLogFile is not null)
            {
                try
                {
                    var dir = Path.GetDirectoryName(_projectLogFile);
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);
                    File.AppendAllText(_projectLogFile, text);
                }
                catch
                {
                }
            }
        }

        RunOnUi(() =>
        {
            Lines.Add(line);
            while (Lines.Count > 1000)
                Lines.RemoveAt(0);
        });
    }

    private static void RunOnUi(Action action)
    {
        var app = Avalonia.Application.Current;
        if (app?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)
        {
            var dispatcher = Avalonia.Threading.Dispatcher.UIThread;
            if (dispatcher.CheckAccess())
                action();
            else
                dispatcher.Post(action);
            return;
        }
        action();
    }
}
