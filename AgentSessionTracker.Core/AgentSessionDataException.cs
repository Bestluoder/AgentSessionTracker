using System;
using System.Runtime.Serialization;

namespace AgentSessionTracker.Core
{
    [Serializable]
    public sealed class AgentSessionDataException : Exception
    {
        public AgentSessionDataException(string message, string storagePath, Exception innerException)
            : base(message, innerException)
        {
            StoragePath = storagePath;
        }

        private AgentSessionDataException(SerializationInfo info, StreamingContext context)
            : base(info, context)
        {
            StoragePath = info.GetString(nameof(StoragePath));
        }

        public string StoragePath { get; }

        public override void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            if (info == null)
            {
                throw new ArgumentNullException(nameof(info));
            }

            info.AddValue(nameof(StoragePath), StoragePath);
            base.GetObjectData(info, context);
        }
    }
}
