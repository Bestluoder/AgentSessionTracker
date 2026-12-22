namespace AgentSessionTracker.Wpf.Services
{
    public interface IFileDialogService
    {
        string SelectImportPath();

        string SelectExportPath();

        string SelectGitRepositoryPath();

        string SelectAgentTracePath();
    }
}
