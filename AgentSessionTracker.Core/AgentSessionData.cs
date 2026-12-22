using System.Collections.Generic;
using System.Runtime.Serialization;

namespace AgentSessionTracker.Core
{
    [DataContract]
    public sealed class AgentSessionData
    {
        public AgentSessionData()
        {
            Projects = new List<AgentProject>();
            Tasks = new List<AgentTask>();
            Sessions = new List<AgentSessionRecord>();
            ProcessedTraceEvents = new List<AgentTraceEventReceipt>();
        }

        [DataMember(Order = 1)]
        public List<AgentProject> Projects { get; set; }

        [DataMember(Order = 2)]
        public List<AgentTask> Tasks { get; set; }

        [DataMember(Order = 3)]
        public List<AgentSessionRecord> Sessions { get; set; }

        [DataMember(Order = 4, EmitDefaultValue = false)]
        public List<AgentTraceEventReceipt> ProcessedTraceEvents { get; set; }

        internal void EnsureCollections()
        {
            Projects = Projects ?? new List<AgentProject>();
            Tasks = Tasks ?? new List<AgentTask>();
            Sessions = Sessions ?? new List<AgentSessionRecord>();
            ProcessedTraceEvents = ProcessedTraceEvents ?? new List<AgentTraceEventReceipt>();
        }
    }
}
