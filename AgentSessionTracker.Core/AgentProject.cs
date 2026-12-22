using System;
using System.Runtime.Serialization;

namespace AgentSessionTracker.Core
{
    [DataContract]
    public sealed class AgentProject
    {
        [DataMember(Order = 1)]
        public Guid Id { get; set; }

        [DataMember(Order = 2)]
        public string Name { get; set; }

        [DataMember(Order = 3)]
        public string Description { get; set; }

        [DataMember(Order = 4)]
        public ProjectStatus Status { get; set; }

        [DataMember(Order = 5)]
        public DateTime CreatedAt { get; set; }

        [DataMember(Order = 6, EmitDefaultValue = false)]
        public string RepositoryIdentity { get; set; }
    }
}
