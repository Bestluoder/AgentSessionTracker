using System.Runtime.Serialization;

namespace AgentSessionTracker.Core
{
    [DataContract]
    public enum ProjectStatus
    {
        [EnumMember]
        Active = 0,

        [EnumMember]
        Archived = 1
    }

    [DataContract]
    public enum AgentTaskStatus
    {
        [EnumMember]
        Planned = 0,

        [EnumMember]
        InProgress = 1,

        [EnumMember]
        Completed = 2,

        [EnumMember]
        Cancelled = 3
    }

    [DataContract]
    public enum AgentSessionResult
    {
        [EnumMember]
        InProgress = 0,

        [EnumMember]
        Succeeded = 1,

        [EnumMember]
        Failed = 2,

        [EnumMember]
        Cancelled = 3
    }

    [DataContract]
    public enum SessionSourceType
    {
        [EnumMember]
        Manual = 0,

        [EnumMember]
        GitHistory = 1,

        [EnumMember]
        AgentTrace = 2
    }

    [DataContract]
    public enum AgentRole
    {
        [EnumMember]
        Other = 0,

        [EnumMember]
        Main = 1,

        [EnumMember]
        Explorer = 2,

        [EnumMember]
        TestPlanner = 3,

        [EnumMember]
        Reviewer = 4
    }
}
