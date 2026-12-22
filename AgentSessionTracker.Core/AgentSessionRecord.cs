using System;
using System.Runtime.Serialization;

namespace AgentSessionTracker.Core
{
    [DataContract]
    public sealed class AgentSessionRecord
    {
        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            Result = (AgentSessionResult)(-1);
        }

        [DataMember(Order = 1)]
        public Guid Id { get; set; }

        [DataMember(Order = 2)]
        public Guid ProjectId { get; set; }

        [DataMember(Order = 3)]
        public Guid TaskId { get; set; }

        [DataMember(Order = 4)]
        public string AgentName { get; set; }

        [DataMember(Order = 5)]
        public string Model { get; set; }

        [DataMember(Order = 6)]
        public string Branch { get; set; }

        [DataMember(Order = 7)]
        public string CommitHash { get; set; }

        [DataMember(Order = 8)]
        public DateTime StartedAt { get; set; }

        [DataMember(Order = 9)]
        public DateTime? EndedAt { get; set; }

        [DataMember(Order = 10)]
        public AgentSessionResult Result { get; set; }

        [DataMember(Order = 11)]
        public string Summary { get; set; }

        [DataMember(Order = 12, EmitDefaultValue = false)]
        public string TaskTitleSnapshot { get; set; }

        [DataMember(Order = 13, EmitDefaultValue = false)]
        public string RepositoryIdentity { get; set; }

        [DataMember(Order = 14, EmitDefaultValue = false)]
        public string GitAuthor { get; set; }

        [DataMember(Order = 15, EmitDefaultValue = false)]
        public SessionSourceType SourceType { get; set; }

        [DataMember(Order = 16, EmitDefaultValue = false)]
        public AgentRole AgentRole { get; set; }

        [DataMember(Order = 17, EmitDefaultValue = false)]
        public string TraceRunId { get; set; }

        [DataMember(Order = 18, EmitDefaultValue = false)]
        public string ParentRunId { get; set; }

        [DataMember(Order = 19, EmitDefaultValue = false)]
        public string ConversationId { get; set; }

        [DataMember(Order = 20, EmitDefaultValue = false)]
        public string Error { get; set; }

        [IgnoreDataMember]
        public string ParentAgentName { get; set; }
    }
}
