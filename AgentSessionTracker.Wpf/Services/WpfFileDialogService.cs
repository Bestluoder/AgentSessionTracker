using Microsoft.Win32;

namespace AgentSessionTracker.Wpf.Services
{
    public sealed class WpfFileDialogService : IFileDialogService
    {
        private const string JsonFilter = "JSON files (*.json)|*.json|All files (*.*)|*.*";

        public string SelectImportPath()
        {
            var dialog = new OpenFileDialog
            {
                CheckFileExists = true,
                Filter = JsonFilter,
                Multiselect = false,
                Title = "Restore Agent Session Tracker Backup"
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public string SelectExportPath()
        {
            var dialog = new SaveFileDialog
            {
                AddExtension = true,
                DefaultExt = ".json",
                Filter = JsonFilter,
                OverwritePrompt = true,
                Title = "Export Agent Session Tracker Backup"
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public string SelectGitRepositoryPath()
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Select a local Git repository to scan its history",
                ShowNewFolderButton = false
            })
            {
                return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK
                    ? dialog.SelectedPath
                    : null;
            }
        }

        public string SelectAgentTracePath()
        {
            var dialog = new OpenFileDialog
            {
                CheckFileExists = true,
                Filter = "JSON Lines files (*.jsonl)|*.jsonl|All files (*.*)|*.*",
                Multiselect = false,
                Title = "Import Agent Trace JSONL"
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }
    }
}
