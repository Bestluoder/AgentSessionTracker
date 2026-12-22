using System;
using System.Runtime.Serialization;

namespace AgentSessionTracker.Core
{
    [DataContract]
    public sealed class AgentTask
    {
        [DataMember(Order = 1)]
        public Guid Id { get; set; }

        [DataMember(Order = 2)]
        public Guid ProjectId { get; set; }

        [DataMember(Order = 3)]
        public string Title { get; set; }

        [DataMember(Order = 4)]
        public string Description { get; set; }

        [DataMember(Order = 5)]
        public AgentTaskStatus Status { get; set; }

        [DataMember(Order = 6)]
        public DateTime CreatedAt { get; set; }

        [DataMember(Order = 7)]
        public DateTime? CompletedAt { get; set; }

        [DataMember(Order = 8, EmitDefaultValue = false)]
        public string TraceTaskId { get; set; }
    }
}
