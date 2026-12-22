using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using AgentSessionTracker.Core;
using AgentSessionTracker.Wpf.Commands;
using AgentSessionTracker.Wpf.Services;

namespace AgentSessionTracker.Wpf.ViewModels
{
    public sealed class ResultFilterOption
    {
        public ResultFilterOption(string label, AgentSessionResult? result)
        {
            Label = label;
            Result = result;
        }

        public string Label { get; }

        public AgentSessionResult? Result { get; }
    }

    public sealed class AgentFilterOption
    {
        public AgentFilterOption(string label, string agentName)
        {
            Label = label;
            AgentName = agentName;
        }

        public string Label { get; }

        public string AgentName { get; }
    }

    public sealed class MainWindowViewModel : INotifyPropertyChanged
    {
        private readonly IAgentSessionRepository _repository;
        private readonly IFileDialogService _fileDialogService;
        private readonly IGitImportService _gitImportService;
        private readonly IAgentTraceImportService _agentTraceImportService;
        private readonly string _protectedStoragePath;
        private readonly RelayCommand _addSessionCommand;
        private readonly RelayCommand _addTaskCommand;
        private readonly RelayCommand _addProjectCommand;
        private readonly RelayCommand _clearSessionTaskCommand;
        private readonly RelayCommand _clearTaskSelectionCommand;
        private readonly RelayCommand _deleteProjectCommand;
        private readonly RelayCommand _deleteTaskCommand;
        private readonly RelayCommand _confirmGitImportCommand;
        private readonly RelayCommand _cancelGitImportCommand;
        private readonly RelayCommand _importCommand;
        private readonly RelayCommand _importGitCommand;
        private readonly RelayCommand _importAgentTraceCommand;
        private readonly RelayCommand _confirmAgentTraceImportCommand;
        private readonly RelayCommand _cancelAgentTraceImportCommand;
        private bool _canModify;
        private int _completedSessions;
        private AgentSessionData _data;
        private string _errorMessage;
        private int _failedSessions;
        private int _inProgressSessions;
        private GitImportPlan _pendingGitImportPlan;
        private AgentTraceImportPlan _pendingAgentTraceImportPlan;
        private bool _hasGitImportPreview;
        private bool _hasAgentTraceImportPreview;
        private int _agentTracePreviewAppliedCount;
        private int _agentTracePreviewIgnoredCount;
        private string _gitImportPreviewRepositoryName;
        private string _gitImportPreviewRepositoryIdentity;
        private string _newProjectName;
        private string _newSessionAgentName;
        private string _newSessionBranch;
        private string _newSessionCommitHash;
        private DateTime? _newSessionEndedAt;
        private string _newSessionEndedAtText;
        private string _newSessionModel;
        private AgentSessionResult? _newSessionResult;
        private DateTime? _newSessionStartedAt;
        private string _newSessionStartedAtText;
        private string _newSessionSummary;
        private string _newTaskTitle;
        private AgentFilterOption _selectedAgentFilter;
        private AgentProject _selectedProject;
        private ResultFilterOption _selectedResultFilter;
        private AgentTask _selectedSessionTask;
        private AgentTask _selectedTask;
        private int _totalSessions;
        private string _statusMessage;

        public MainWindowViewModel(IAgentSessionRepository repository)
            : this(repository, null, null, null, null)
        {
        }

        public MainWindowViewModel(
            IAgentSessionRepository repository,
            IFileDialogService fileDialogService,
            string protectedStoragePath)
            : this(repository, fileDialogService, protectedStoragePath, null, null)
        {
        }

        public MainWindowViewModel(
            IAgentSessionRepository repository,
            IFileDialogService fileDialogService,
            string protectedStoragePath,
            IGitImportService gitImportService)
            : this(repository, fileDialogService, protectedStoragePath, gitImportService, null)
        {
        }

        public MainWindowViewModel(
            IAgentSessionRepository repository,
            IFileDialogService fileDialogService,
            string protectedStoragePath,
            IGitImportService gitImportService,
            IAgentTraceImportService agentTraceImportService)
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _fileDialogService = fileDialogService;
            _gitImportService = gitImportService;
            _agentTraceImportService = agentTraceImportService;
            _protectedStoragePath = protectedStoragePath;
            _data = LoadData();
            EnsureCollections(_data);

            Projects = new ObservableCollection<AgentProject>(_data.Projects);
            Tasks = new ObservableCollection<AgentTask>();
            Sessions = new ObservableCollection<AgentSessionRecord>();
            GitImportPreviewCommits = new ObservableCollection<GitCommitRecord>();
            AgentTraceImportPreviewEvents = new ObservableCollection<AgentTracePreviewItem>();
            SessionResults = new ObservableCollection<AgentSessionResult>(
                Enum.GetValues(typeof(AgentSessionResult)).Cast<AgentSessionResult>());
            ResultFilters = new ObservableCollection<ResultFilterOption>
            {
                new ResultFilterOption("All", null),
                new ResultFilterOption("In Progress", AgentSessionResult.InProgress),
                new ResultFilterOption("Succeeded", AgentSessionResult.Succeeded),
                new ResultFilterOption("Failed", AgentSessionResult.Failed),
                new ResultFilterOption("Cancelled", AgentSessionResult.Cancelled)
            };
            AgentFilters = new ObservableCollection<AgentFilterOption>
            {
                new AgentFilterOption("All", null)
            };
            _selectedResultFilter = ResultFilters[0];
            _selectedAgentFilter = AgentFilters[0];

            _addProjectCommand = new RelayCommand(AddProject, CanModifyFormalData);
            _deleteProjectCommand = new RelayCommand(
                DeleteProject,
                () => CanModifyFormalData() && SelectedProject != null);
            _addTaskCommand = new RelayCommand(
                AddTask,
                () => CanModifyFormalData() && SelectedProject != null);
            _deleteTaskCommand = new RelayCommand(
                DeleteTask,
                () => CanModifyFormalData() && SelectedTask != null);
            _addSessionCommand = new RelayCommand(
                AddSession,
                () => CanModifyFormalData() && SelectedProject != null);
            _clearSessionTaskCommand = new RelayCommand(
                ClearSessionTask,
                () => _canModify && SelectedSessionTask != null);
            _clearTaskSelectionCommand = new RelayCommand(
                ClearTaskSelection,
                () => SelectedTask != null);
            AddProjectCommand = _addProjectCommand;
            DeleteProjectCommand = _deleteProjectCommand;
            AddTaskCommand = _addTaskCommand;
            DeleteTaskCommand = _deleteTaskCommand;
            AddSessionCommand = _addSessionCommand;
            ClearSessionTaskCommand = _clearSessionTaskCommand;
            ClearTaskSelectionCommand = _clearTaskSelectionCommand;
            _importCommand = new RelayCommand(
                ImportData,
                () => CanModifyFormalData() && _fileDialogService != null);
            ImportCommand = _importCommand;
            ExportCommand = new RelayCommand(ExportData, () => _canModify && _fileDialogService != null);
            _importGitCommand = new RelayCommand(
                ImportGitRepository,
                () => CanModifyFormalData() && _fileDialogService != null && _gitImportService != null);
            ImportGitCommand = _importGitCommand;
            _importAgentTraceCommand = new RelayCommand(
                ImportAgentTrace,
                () => CanModifyFormalData() &&
                    _fileDialogService != null &&
                    _agentTraceImportService != null);
            ImportAgentTraceCommand = _importAgentTraceCommand;
            _confirmGitImportCommand = new RelayCommand(
                ConfirmGitImport,
                () => _canModify &&
                    _pendingGitImportPlan != null &&
                    _pendingGitImportPlan.Commits.Count != 0);
            _cancelGitImportCommand = new RelayCommand(
                CancelGitImport,
                () => _pendingGitImportPlan != null);
            ConfirmGitImportCommand = _confirmGitImportCommand;
            CancelGitImportCommand = _cancelGitImportCommand;
            _confirmAgentTraceImportCommand = new RelayCommand(
                ConfirmAgentTraceImport,
                () => _canModify &&
                    _pendingAgentTraceImportPlan != null &&
                    _pendingAgentTraceImportPlan.AppliedEventCount != 0);
            _cancelAgentTraceImportCommand = new RelayCommand(
                CancelAgentTraceImport,
                () => _pendingAgentTraceImportPlan != null);
            ConfirmAgentTraceImportCommand = _confirmAgentTraceImportCommand;
            CancelAgentTraceImportCommand = _cancelAgentTraceImportCommand;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public ObservableCollection<AgentProject> Projects { get; }

        public ObservableCollection<AgentTask> Tasks { get; }

        public ObservableCollection<AgentSessionRecord> Sessions { get; }

        public ObservableCollection<GitCommitRecord> GitImportPreviewCommits { get; }

        public ObservableCollection<AgentTracePreviewItem> AgentTraceImportPreviewEvents { get; }

        public ObservableCollection<AgentSessionResult> SessionResults { get; }

        public ObservableCollection<ResultFilterOption> ResultFilters { get; }

        public ObservableCollection<AgentFilterOption> AgentFilters { get; }

        public ICommand AddProjectCommand { get; }

        public ICommand DeleteProjectCommand { get; }

        public ICommand AddTaskCommand { get; }

        public ICommand DeleteTaskCommand { get; }

        public ICommand AddSessionCommand { get; }

        public ICommand ClearSessionTaskCommand { get; }

        public ICommand ClearTaskSelectionCommand { get; }

        public ICommand ImportCommand { get; }

        public ICommand ExportCommand { get; }

        public ICommand ImportGitCommand { get; }

        public ICommand ConfirmGitImportCommand { get; }

        public ICommand CancelGitImportCommand { get; }

        public ICommand ImportAgentTraceCommand { get; }

        public ICommand ConfirmAgentTraceImportCommand { get; }

        public ICommand CancelAgentTraceImportCommand { get; }

        public bool HasGitImportPreview
        {
            get => _hasGitImportPreview;
            private set => SetProperty(ref _hasGitImportPreview, value);
        }

        public bool HasAgentTraceImportPreview
        {
            get => _hasAgentTraceImportPreview;
            private set => SetProperty(ref _hasAgentTraceImportPreview, value);
        }

        public int AgentTracePreviewAppliedCount
        {
            get => _agentTracePreviewAppliedCount;
            private set => SetProperty(ref _agentTracePreviewAppliedCount, value);
        }

        public int AgentTracePreviewIgnoredCount
        {
            get => _agentTracePreviewIgnoredCount;
            private set => SetProperty(ref _agentTracePreviewIgnoredCount, value);
        }

        public string GitImportPreviewRepositoryName
        {
            get => _gitImportPreviewRepositoryName;
            private set => SetProperty(ref _gitImportPreviewRepositoryName, value);
        }

        public string GitImportPreviewRepositoryIdentity
        {
            get => _gitImportPreviewRepositoryIdentity;
            private set => SetProperty(ref _gitImportPreviewRepositoryIdentity, value);
        }

        public string NewProjectName
        {
            get => _newProjectName;
            set => SetProperty(ref _newProjectName, value);
        }

        public string NewTaskTitle
        {
            get => _newTaskTitle;
            set => SetProperty(ref _newTaskTitle, value);
        }

        public string NewSessionAgentName
        {
            get => _newSessionAgentName;
            set => SetProperty(ref _newSessionAgentName, value);
        }

        public string NewSessionModel
        {
            get => _newSessionModel;
            set => SetProperty(ref _newSessionModel, value);
        }

        public string NewSessionBranch
        {
            get => _newSessionBranch;
            set => SetProperty(ref _newSessionBranch, value);
        }

        public string NewSessionCommitHash
        {
            get => _newSessionCommitHash;
            set => SetProperty(ref _newSessionCommitHash, value);
        }

        public DateTime? NewSessionStartedAt
        {
            get => _newSessionStartedAt;
            set
            {
                if (SetProperty(ref _newSessionStartedAt, value))
                {
                    SetProperty(
                        ref _newSessionStartedAtText,
                        FormatDateTime(value),
                        nameof(NewSessionStartedAtText));
                }
            }
        }

        public DateTime? NewSessionEndedAt
        {
            get => _newSessionEndedAt;
            set
            {
                if (SetProperty(ref _newSessionEndedAt, value))
                {
                    SetProperty(
                        ref _newSessionEndedAtText,
                        FormatDateTime(value),
                        nameof(NewSessionEndedAtText));
                }
            }
        }

        public string NewSessionStartedAtText
        {
            get => _newSessionStartedAtText;
            set
            {
                if (SetProperty(ref _newSessionStartedAtText, value))
                {
                    UpdateParsedDateTime(value, ref _newSessionStartedAt, nameof(NewSessionStartedAt));
                }
            }
        }

        public string NewSessionEndedAtText
        {
            get => _newSessionEndedAtText;
            set
            {
                if (SetProperty(ref _newSessionEndedAtText, value))
                {
                    UpdateParsedDateTime(value, ref _newSessionEndedAt, nameof(NewSessionEndedAt));
                }
            }
        }

        public AgentSessionResult? NewSessionResult
        {
            get => _newSessionResult;
            set => SetProperty(ref _newSessionResult, value);
        }

        public string NewSessionSummary
        {
            get => _newSessionSummary;
            set => SetProperty(ref _newSessionSummary, value);
        }

        public string ErrorMessage
        {
            get => _errorMessage;
            private set => SetProperty(ref _errorMessage, value);
        }

        public string StatusMessage
        {
            get => _statusMessage;
            private set => SetProperty(ref _statusMessage, value);
        }

        public int TotalSessions
        {
            get => _totalSessions;
            private set => SetProperty(ref _totalSessions, value);
        }

        public int CompletedSessions
        {
            get => _completedSessions;
            private set => SetProperty(ref _completedSessions, value);
        }

        public int FailedSessions
        {
            get => _failedSessions;
            private set => SetProperty(ref _failedSessions, value);
        }

        public int InProgressSessions
        {
            get => _inProgressSessions;
            private set => SetProperty(ref _inProgressSessions, value);
        }

        public AgentProject SelectedProject
        {
            get => _selectedProject;
            set
            {
                if (!SetProperty(ref _selectedProject, value))
                {
                    return;
                }

                RefreshTasks();
                SelectedTask = null;
                SelectedSessionTask = null;
                ResetFiltersForProject();
                _deleteProjectCommand.RaiseCanExecuteChanged();
                _addTaskCommand.RaiseCanExecuteChanged();
                _addSessionCommand.RaiseCanExecuteChanged();
            }
        }

        public AgentTask SelectedTask
        {
            get => _selectedTask;
            set
            {
                if (SetProperty(ref _selectedTask, value))
                {
                    _deleteTaskCommand.RaiseCanExecuteChanged();
                    _clearTaskSelectionCommand.RaiseCanExecuteChanged();
                    RefreshAgentFilters();
                    RefreshSessions();
                }
            }
        }

        public AgentTask SelectedSessionTask
        {
            get => _selectedSessionTask;
            set
            {
                if (SetProperty(ref _selectedSessionTask, value))
                {
                    _clearSessionTaskCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public ResultFilterOption SelectedResultFilter
        {
            get => _selectedResultFilter;
            set
            {
                if (SetProperty(ref _selectedResultFilter, value))
                {
                    RefreshSessions();
                }
            }
        }

        public AgentFilterOption SelectedAgentFilter
        {
            get => _selectedAgentFilter;
            set
            {
                if (SetProperty(ref _selectedAgentFilter, value))
                {
                    RefreshSessions();
                }
            }
        }

        private AgentSessionData LoadData()
        {
            try
            {
                AgentSessionData data = _repository.Load();
                if (data == null)
                {
                    throw new InvalidOperationException("The repository returned no session data.");
                }

                _canModify = true;
                return data;
            }
            catch (Exception exception)
            {
                _canModify = false;
                ErrorMessage = "Saved data could not be loaded. Editing is disabled to protect the existing file. " +
                    exception.Message;
                return new AgentSessionData();
            }
        }

        private void ImportData()
        {
            try
            {
                string path = _fileDialogService.SelectImportPath();
                if (string.IsNullOrWhiteSpace(path))
                {
                    return;
                }

                AgentSessionData candidate = new JsonAgentSessionRepository(path).LoadExisting();
                AgentSessionDataValidator.ValidateForImport(candidate);
                _repository.Save(candidate);
                ApplyImportedData(candidate);
                ErrorMessage = string.Empty;
                StatusMessage = "Backup restore completed. Import replaced the current data with the validated JSON data.";
            }
            catch (Exception exception)
            {
                StatusMessage = "Backup restore failed. " + exception.Message;
            }
        }

        private void ExportData()
        {
            try
            {
                string path = _fileDialogService.SelectExportPath();
                if (string.IsNullOrWhiteSpace(path))
                {
                    return;
                }

                if (PathsAreEqual(path, _protectedStoragePath))
                {
                    throw new InvalidOperationException(
                        "Choose a path other than the official application data file.");
                }

                new JsonAgentSessionRepository(path).Save(CopyData());
                StatusMessage = "Backup export completed. Export wrote the complete data set to the selected JSON file.";
            }
            catch (Exception exception)
            {
                StatusMessage = "Backup export failed. " + exception.Message;
            }
        }

        private void ImportGitRepository()
        {
            try
            {
                string path = _fileDialogService.SelectGitRepositoryPath();
                if (string.IsNullOrWhiteSpace(path))
                {
                    return;
                }

                GitImportPlan plan = _gitImportService.Prepare(path, CopyData());
                if (plan == null || plan.CandidateData == null || plan.Commits == null)
                {
                    throw new InvalidOperationException("Git History scan did not produce a complete preview.");
                }

                AgentSessionDataValidator.ValidateForImport(plan.CandidateData);
                SetPendingGitImport(plan);
                StatusMessage = plan.Commits.Count == 0
                    ? "Git History preview is ready. No new commits were found."
                    : string.Format(
                        CultureInfo.CurrentCulture,
                        "Git History preview is ready with {0} new commit(s). Confirm to save.",
                        plan.Commits.Count);
            }
            catch (Exception exception)
            {
                StatusMessage = "Git History scan failed. " + exception.Message;
            }
        }

        private void ConfirmGitImport()
        {
            GitImportPlan plan = _pendingGitImportPlan;
            if (plan == null || plan.Commits.Count == 0)
            {
                return;
            }

            try
            {
                AgentSessionDataValidator.ValidateForImport(plan.CandidateData);
                _repository.Save(plan.CandidateData);
                ApplyImportedData(plan.CandidateData);
                int importedCount = plan.Commits.Count;
                ClearPendingGitImport();
                ErrorMessage = string.Empty;
                StatusMessage = string.Format(
                    CultureInfo.CurrentCulture,
                    "Git History import completed. {0} new commit(s) were saved and applied.",
                    importedCount);
            }
            catch (Exception exception)
            {
                StatusMessage = "Git History import failed. " + exception.Message;
            }
        }

        private void CancelGitImport()
        {
            if (_pendingGitImportPlan == null)
            {
                return;
            }

            ClearPendingGitImport();
            StatusMessage = "Git History preview was cancelled. No data was changed.";
        }

        private void ImportAgentTrace()
        {
            try
            {
                string path = _fileDialogService.SelectAgentTracePath();
                if (string.IsNullOrWhiteSpace(path))
                {
                    return;
                }

                AgentTraceImportPlan plan = _agentTraceImportService.Prepare(path, CopyData());
                if (plan == null || plan.CandidateData == null || plan.Events == null)
                {
                    throw new InvalidOperationException("Agent Trace import did not produce a complete preview.");
                }

                AgentSessionDataValidator.ValidateForImport(plan.CandidateData);
                SetPendingAgentTraceImport(plan);
                StatusMessage = string.Format(
                    CultureInfo.CurrentCulture,
                    "Agent Trace preview is ready: {0} event(s) to apply, {1} duplicate event(s) to ignore. Confirm to save.",
                    plan.AppliedEventCount,
                    plan.IgnoredEventCount);
            }
            catch (Exception exception)
            {
                StatusMessage = "Agent Trace import failed. " + exception.Message;
            }
        }

        private void ConfirmAgentTraceImport()
        {
            AgentTraceImportPlan plan = _pendingAgentTraceImportPlan;
            if (plan == null || plan.AppliedEventCount == 0)
            {
                return;
            }

            try
            {
                AgentSessionDataValidator.ValidateForImport(plan.CandidateData);
                _repository.Save(plan.CandidateData);
                ApplyImportedData(plan.CandidateData);
                int appliedCount = plan.AppliedEventCount;
                int ignoredCount = plan.IgnoredEventCount;
                ClearPendingAgentTraceImport();
                ErrorMessage = string.Empty;
                StatusMessage = string.Format(
                    CultureInfo.CurrentCulture,
                    "Agent Trace import completed. {0} event(s) applied and {1} duplicate event(s) ignored.",
                    appliedCount,
                    ignoredCount);
            }
            catch (Exception exception)
            {
                StatusMessage = "Agent Trace import failed. " + exception.Message;
            }
        }

        private void CancelAgentTraceImport()
        {
            if (_pendingAgentTraceImportPlan == null)
            {
                return;
            }

            ClearPendingAgentTraceImport();
            StatusMessage = "Agent Trace preview was cancelled. No data was changed.";
        }

        private void SetPendingAgentTraceImport(AgentTraceImportPlan plan)
        {
            _pendingAgentTraceImportPlan = plan;
            AgentTraceImportPreviewEvents.Clear();
            foreach (AgentTracePreviewItem traceEvent in plan.Events)
            {
                AgentTraceImportPreviewEvents.Add(traceEvent);
            }

            AgentTracePreviewAppliedCount = plan.AppliedEventCount;
            AgentTracePreviewIgnoredCount = plan.IgnoredEventCount;
            HasAgentTraceImportPreview = true;
            _confirmAgentTraceImportCommand.RaiseCanExecuteChanged();
            _cancelAgentTraceImportCommand.RaiseCanExecuteChanged();
            RaiseFormalMutationCommandStates();
        }

        private void ClearPendingAgentTraceImport()
        {
            _pendingAgentTraceImportPlan = null;
            AgentTraceImportPreviewEvents.Clear();
            AgentTracePreviewAppliedCount = 0;
            AgentTracePreviewIgnoredCount = 0;
            HasAgentTraceImportPreview = false;
            _confirmAgentTraceImportCommand.RaiseCanExecuteChanged();
            _cancelAgentTraceImportCommand.RaiseCanExecuteChanged();
            RaiseFormalMutationCommandStates();
        }

        private void SetPendingGitImport(GitImportPlan plan)
        {
            _pendingGitImportPlan = plan;
            GitImportPreviewCommits.Clear();
            foreach (GitCommitRecord commit in plan.Commits)
            {
                GitImportPreviewCommits.Add(commit);
            }

            GitImportPreviewRepositoryName = plan.RepositoryName;
            GitImportPreviewRepositoryIdentity = plan.RepositoryIdentity;
            HasGitImportPreview = true;
            _confirmGitImportCommand.RaiseCanExecuteChanged();
            _cancelGitImportCommand.RaiseCanExecuteChanged();
            RaiseFormalMutationCommandStates();
        }

        private void ClearPendingGitImport()
        {
            _pendingGitImportPlan = null;
            GitImportPreviewCommits.Clear();
            GitImportPreviewRepositoryName = string.Empty;
            GitImportPreviewRepositoryIdentity = string.Empty;
            HasGitImportPreview = false;
            _confirmGitImportCommand.RaiseCanExecuteChanged();
            _cancelGitImportCommand.RaiseCanExecuteChanged();
            RaiseFormalMutationCommandStates();
        }

        private bool CanModifyFormalData()
        {
            return _canModify &&
                _pendingGitImportPlan == null &&
                _pendingAgentTraceImportPlan == null;
        }

        private void RaiseFormalMutationCommandStates()
        {
            _addProjectCommand.RaiseCanExecuteChanged();
            _deleteProjectCommand.RaiseCanExecuteChanged();
            _addTaskCommand.RaiseCanExecuteChanged();
            _deleteTaskCommand.RaiseCanExecuteChanged();
            _addSessionCommand.RaiseCanExecuteChanged();
            _importCommand.RaiseCanExecuteChanged();
            _importGitCommand.RaiseCanExecuteChanged();
            _importAgentTraceCommand.RaiseCanExecuteChanged();
        }

        private void ApplyImportedData(AgentSessionData candidate)
        {
            _data = candidate;
            Projects.Clear();
            foreach (AgentProject project in candidate.Projects)
            {
                Projects.Add(project);
            }

            _selectedProject = null;
            _selectedTask = null;
            _selectedSessionTask = null;
            OnPropertyChanged(nameof(SelectedProject));
            OnPropertyChanged(nameof(SelectedTask));
            OnPropertyChanged(nameof(SelectedSessionTask));

            Tasks.Clear();
            Sessions.Clear();
            _selectedResultFilter = ResultFilters[0];
            OnPropertyChanged(nameof(SelectedResultFilter));
            AgentFilters.Clear();
            AgentFilters.Add(new AgentFilterOption("All", null));
            _selectedAgentFilter = AgentFilters[0];
            OnPropertyChanged(nameof(SelectedAgentFilter));
            UpdateStatistics();

            _deleteProjectCommand.RaiseCanExecuteChanged();
            _addTaskCommand.RaiseCanExecuteChanged();
            _deleteTaskCommand.RaiseCanExecuteChanged();
            _addSessionCommand.RaiseCanExecuteChanged();
            _clearSessionTaskCommand.RaiseCanExecuteChanged();
            _clearTaskSelectionCommand.RaiseCanExecuteChanged();
        }

        private static bool PathsAreEqual(string first, string second)
        {
            if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second))
            {
                return false;
            }

            return string.Equals(
                Path.GetFullPath(first).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.GetFullPath(second).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }

        private void AddProject()
        {
            string name = Trim(NewProjectName);
            if (name.Length == 0)
            {
                ErrorMessage = "Project name is required.";
                return;
            }

            if (_data.Projects.Any(project =>
                project != null &&
                string.Equals(Trim(project.Name), name, StringComparison.OrdinalIgnoreCase)))
            {
                ErrorMessage = "A project with this name already exists.";
                return;
            }

            var projectToAdd = new AgentProject
            {
                Id = Guid.NewGuid(),
                Name = name,
                Status = ProjectStatus.Active,
                CreatedAt = DateTime.UtcNow
            };
            AgentSessionData candidate = CopyData();
            candidate.Projects.Add(projectToAdd);
            if (!TrySave(candidate))
            {
                return;
            }

            _data = candidate;
            Projects.Add(projectToAdd);
            NewProjectName = string.Empty;
            SelectedProject = projectToAdd;
        }

        private void DeleteProject()
        {
            AgentProject projectToDelete = SelectedProject;
            if (projectToDelete == null)
            {
                return;
            }

            AgentSessionData candidate = CopyData();
            candidate.Projects.RemoveAll(project => project != null && project.Id == projectToDelete.Id);
            candidate.Tasks.RemoveAll(task => task != null && task.ProjectId == projectToDelete.Id);
            candidate.Sessions.RemoveAll(session => session != null && session.ProjectId == projectToDelete.Id);
            if (!TrySave(candidate))
            {
                return;
            }

            _data = candidate;
            Projects.Remove(projectToDelete);
            SelectedProject = null;
        }

        private void AddTask()
        {
            AgentProject project = SelectedProject;
            if (project == null)
            {
                return;
            }

            string title = Trim(NewTaskTitle);
            if (title.Length == 0)
            {
                ErrorMessage = "Task title is required.";
                return;
            }

            var taskToAdd = new AgentTask
            {
                Id = Guid.NewGuid(),
                ProjectId = project.Id,
                Title = title,
                Status = AgentTaskStatus.Planned,
                CreatedAt = DateTime.UtcNow
            };
            AgentSessionData candidate = CopyData();
            candidate.Tasks.Add(taskToAdd);
            if (!TrySave(candidate))
            {
                return;
            }

            _data = candidate;
            Tasks.Add(taskToAdd);
            NewTaskTitle = string.Empty;
            SelectedTask = taskToAdd;
        }

        private void DeleteTask()
        {
            AgentTask taskToDelete = SelectedTask;
            if (taskToDelete == null)
            {
                return;
            }

            if (_data.Sessions.Any(session =>
                session != null &&
                session.TaskId == taskToDelete.Id &&
                session.SourceType == SessionSourceType.AgentTrace))
            {
                ErrorMessage = "Agent Trace tasks cannot be deleted while Agent Trace sessions reference them.";
                return;
            }

            AgentSessionData candidate = CopyData();
            candidate.Tasks.RemoveAll(task => task != null && task.Id == taskToDelete.Id);
            for (int index = 0; index < candidate.Sessions.Count; index++)
            {
                AgentSessionRecord session = candidate.Sessions[index];
                if (session == null || session.TaskId != taskToDelete.Id)
                {
                    continue;
                }

                AgentSessionRecord unlinkedSession = CopySession(session);
                unlinkedSession.TaskId = Guid.Empty;
                if (string.IsNullOrWhiteSpace(unlinkedSession.TaskTitleSnapshot))
                {
                    unlinkedSession.TaskTitleSnapshot = Trim(taskToDelete.Title);
                }

                candidate.Sessions[index] = unlinkedSession;
            }

            if (!TrySave(candidate))
            {
                return;
            }

            _data = candidate;
            Tasks.Remove(taskToDelete);
            if (SelectedSessionTask != null && SelectedSessionTask.Id == taskToDelete.Id)
            {
                SelectedSessionTask = null;
            }

            SelectedTask = null;
            RefreshAgentFilters();
            RefreshSessions();
        }

        private void AddSession()
        {
            AgentProject project = SelectedProject;
            if (project == null)
            {
                return;
            }

            string agentName = Trim(NewSessionAgentName);
            string model = Trim(NewSessionModel);
            if (agentName.Length == 0)
            {
                ErrorMessage = "Agent name is required.";
                return;
            }

            if (model.Length == 0)
            {
                ErrorMessage = "Model is required.";
                return;
            }

            DateTime startedAt;
            if (string.IsNullOrWhiteSpace(NewSessionStartedAtText))
            {
                ErrorMessage = "Start time is required.";
                return;
            }

            if (!TryParseDateTime(NewSessionStartedAtText, out startedAt))
            {
                ErrorMessage = "Enter a valid start time.";
                return;
            }

            if (!NewSessionResult.HasValue)
            {
                ErrorMessage = "Result status is required.";
                return;
            }

            DateTime? endedAt = null;
            if (!string.IsNullOrWhiteSpace(NewSessionEndedAtText))
            {
                DateTime parsedEnd;
                if (!TryParseDateTime(NewSessionEndedAtText, out parsedEnd))
                {
                    ErrorMessage = "Enter a valid end time.";
                    return;
                }

                endedAt = parsedEnd;
            }

            if (endedAt.HasValue && endedAt.Value < startedAt)
            {
                ErrorMessage = "End time cannot be earlier than start time.";
                return;
            }

            AgentTask task = SelectedSessionTask;
            if (task != null && !_data.Tasks.Any(candidate =>
                candidate != null && candidate.Id == task.Id && candidate.ProjectId == project.Id))
            {
                ErrorMessage = "The selected task does not belong to the selected project.";
                return;
            }

            var sessionToAdd = new AgentSessionRecord
            {
                Id = Guid.NewGuid(),
                ProjectId = project.Id,
                TaskId = task == null ? Guid.Empty : task.Id,
                TaskTitleSnapshot = task == null ? string.Empty : Trim(task.Title),
                AgentName = agentName,
                Model = model,
                Branch = Trim(NewSessionBranch),
                CommitHash = Trim(NewSessionCommitHash),
                StartedAt = startedAt,
                EndedAt = endedAt,
                Result = NewSessionResult.Value,
                Summary = Trim(NewSessionSummary)
            };
            AgentSessionData candidateData = CopyData();
            candidateData.Sessions.Add(sessionToAdd);
            if (!TrySave(candidateData))
            {
                return;
            }

            _data = candidateData;
            ClearSessionInput();
            RefreshAgentFilters();
            RefreshSessions();
        }

        private void ClearSessionInput()
        {
            SelectedSessionTask = null;
            NewSessionAgentName = string.Empty;
            NewSessionModel = string.Empty;
            NewSessionBranch = string.Empty;
            NewSessionCommitHash = string.Empty;
            NewSessionStartedAt = null;
            NewSessionEndedAt = null;
            NewSessionResult = null;
            NewSessionSummary = string.Empty;
        }

        private void ClearSessionTask()
        {
            SelectedSessionTask = null;
        }

        private void ClearTaskSelection()
        {
            SelectedTask = null;
        }

        private AgentSessionData CopyData()
        {
            return new AgentSessionData
            {
                Projects = new List<AgentProject>(_data.Projects),
                Tasks = new List<AgentTask>(_data.Tasks),
                Sessions = new List<AgentSessionRecord>(_data.Sessions),
                ProcessedTraceEvents = new List<AgentTraceEventReceipt>(_data.ProcessedTraceEvents)
            };
        }

        private static AgentSessionRecord CopySession(AgentSessionRecord session)
        {
            return new AgentSessionRecord
            {
                Id = session.Id,
                ProjectId = session.ProjectId,
                TaskId = session.TaskId,
                AgentName = session.AgentName,
                Model = session.Model,
                Branch = session.Branch,
                CommitHash = session.CommitHash,
                StartedAt = session.StartedAt,
                EndedAt = session.EndedAt,
                Result = session.Result,
                Summary = session.Summary,
                TaskTitleSnapshot = session.TaskTitleSnapshot,
                RepositoryIdentity = session.RepositoryIdentity,
                GitAuthor = session.GitAuthor,
                SourceType = session.SourceType,
                AgentRole = session.AgentRole,
                TraceRunId = session.TraceRunId,
                ParentRunId = session.ParentRunId,
                ConversationId = session.ConversationId,
                Error = session.Error
            };
        }

        private bool TrySave(AgentSessionData candidate)
        {
            try
            {
                _repository.Save(candidate);
                ErrorMessage = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                ErrorMessage = "Changes could not be saved. " + exception.Message;
                return false;
            }
        }

        private void RefreshTasks()
        {
            Tasks.Clear();
            if (SelectedProject == null)
            {
                return;
            }

            foreach (AgentTask task in _data.Tasks.Where(task =>
                task != null && task.ProjectId == SelectedProject.Id))
            {
                Tasks.Add(task);
            }
        }

        private void ResetFiltersForProject()
        {
            _selectedResultFilter = ResultFilters[0];
            OnPropertyChanged(nameof(SelectedResultFilter));
            RefreshAgentFilters();
            RefreshSessions();
        }

        private void RefreshAgentFilters()
        {
            string selectedName = SelectedAgentFilter?.AgentName;
            AgentFilters.Clear();
            AgentFilters.Add(new AgentFilterOption("All", null));

            if (SelectedProject != null)
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (AgentSessionRecord session in _data.Sessions.Where(session =>
                    session != null &&
                    session.ProjectId == SelectedProject.Id &&
                    (SelectedTask == null || session.TaskId == SelectedTask.Id)))
                {
                    string name = Trim(session.AgentName);
                    if (name.Length > 0)
                    {
                        names.Add(name);
                    }
                }

                foreach (string name in names.OrderBy(value => value, StringComparer.OrdinalIgnoreCase))
                {
                    AgentFilters.Add(new AgentFilterOption(name, name));
                }
            }

            AgentFilterOption selection = AgentFilters.FirstOrDefault(option =>
                selectedName != null &&
                string.Equals(option.AgentName, selectedName, StringComparison.OrdinalIgnoreCase)) ?? AgentFilters[0];
            _selectedAgentFilter = selection;
            OnPropertyChanged(nameof(SelectedAgentFilter));
        }

        private void RefreshSessions()
        {
            Sessions.Clear();
            if (SelectedProject != null)
            {
                AgentSessionResult? result = SelectedResultFilter?.Result;
                string agentName = SelectedAgentFilter?.AgentName;
                foreach (AgentSessionRecord session in _data.Sessions.Where(session =>
                    session != null &&
                    session.ProjectId == SelectedProject.Id &&
                    (SelectedTask == null || session.TaskId == SelectedTask.Id) &&
                    (!result.HasValue || session.Result == result.Value) &&
                    (agentName == null || string.Equals(
                        Trim(session.AgentName),
                        Trim(agentName),
                        StringComparison.OrdinalIgnoreCase))))
                {
                    Sessions.Add(SessionForDisplay(session));
                }
            }

            UpdateStatistics();
        }

        private void UpdateStatistics()
        {
            TotalSessions = Sessions.Count;
            CompletedSessions = Sessions.Count(session => session.Result == AgentSessionResult.Succeeded);
            FailedSessions = Sessions.Count(session => session.Result == AgentSessionResult.Failed);
            InProgressSessions = Sessions.Count(session => session.Result == AgentSessionResult.InProgress);
        }

        private AgentSessionRecord SessionForDisplay(AgentSessionRecord session)
        {
            AgentSessionRecord displaySession = CopySession(session);
            if (string.IsNullOrWhiteSpace(displaySession.TaskTitleSnapshot) && session.TaskId != Guid.Empty)
            {
                AgentTask task = _data.Tasks.FirstOrDefault(candidate =>
                    candidate != null && candidate.Id == session.TaskId);
                if (task != null)
                {
                    displaySession.TaskTitleSnapshot = Trim(task.Title);
                }
            }

            if (!string.IsNullOrWhiteSpace(session.ParentRunId))
            {
                AgentSessionRecord parent = _data.Sessions.FirstOrDefault(candidate =>
                    candidate != null &&
                    candidate.ProjectId == session.ProjectId &&
                    candidate.SourceType == SessionSourceType.AgentTrace &&
                    string.Equals(candidate.TraceRunId, session.ParentRunId, StringComparison.Ordinal));
                displaySession.ParentAgentName = parent?.AgentName;
            }

            return displaySession;
        }

        private static string FormatDateTime(DateTime? value)
        {
            return value.HasValue
                ? value.Value.ToString("o", CultureInfo.InvariantCulture)
                : string.Empty;
        }

        private void UpdateParsedDateTime(string text, ref DateTime? field, string propertyName)
        {
            DateTime parsed;
            DateTime? value = TryParseDateTime(text, out parsed) ? parsed : (DateTime?)null;
            if (!EqualityComparer<DateTime?>.Default.Equals(field, value))
            {
                field = value;
                OnPropertyChanged(propertyName);
            }
        }

        private static bool TryParseDateTime(string text, out DateTime value)
        {
            return DateTime.TryParse(
                text,
                CultureInfo.CurrentCulture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.RoundtripKind,
                out value) ||
                DateTime.TryParse(
                    text,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.RoundtripKind,
                    out value);
        }

        private static string Trim(string value)
        {
            return (value ?? string.Empty).Trim();
        }

        private static void EnsureCollections(AgentSessionData data)
        {
            data.Projects = data.Projects ?? new List<AgentProject>();
            data.Tasks = data.Tasks ?? new List<AgentTask>();
            data.Sessions = data.Sessions ?? new List<AgentSessionRecord>();
            data.ProcessedTraceEvents = data.ProcessedTraceEvents ?? new List<AgentTraceEventReceipt>();
        }

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
            {
                return false;
            }

            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }
    }
}
