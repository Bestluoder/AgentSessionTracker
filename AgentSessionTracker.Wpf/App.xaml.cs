using System;
using System.IO;
using System.Windows;
using AgentSessionTracker.Core;
using AgentSessionTracker.Wpf.Services;
using AgentSessionTracker.Wpf.ViewModels;

namespace AgentSessionTracker.Wpf
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            string storagePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AgentSessionTracker",
                "sessions.json");
            var window = new MainWindow
            {
                DataContext = new MainWindowViewModel(
                    new JsonAgentSessionRepository(storagePath),
                    new WpfFileDialogService(),
                    storagePath,
                    new GitImportService(new ProcessGitCommandRunner()),
                    new AgentTraceImportService())
            };
            MainWindow = window;
            window.Show();
        }
    }
}
