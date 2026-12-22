using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Xml;

namespace AgentSessionTracker.Core
{
    public sealed class JsonAgentSessionRepository : IAgentSessionRepository
    {
        private readonly DataContractJsonSerializer _serializer =
            new DataContractJsonSerializer(typeof(AgentSessionData));

        public JsonAgentSessionRepository(string storagePath)
        {
            if (string.IsNullOrWhiteSpace(storagePath))
            {
                throw new ArgumentException("A storage path is required.", nameof(storagePath));
            }

            StoragePath = storagePath;
        }

        public string StoragePath { get; }

        public AgentSessionData Load()
        {
            if (!File.Exists(StoragePath))
            {
                return new AgentSessionData();
            }

            return LoadExisting();
        }

        public AgentSessionData LoadExisting()
        {
            try
            {
                using (var stream = new FileStream(StoragePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var data = _serializer.ReadObject(stream) as AgentSessionData;
                    if (data == null)
                    {
                        throw new SerializationException("The JSON document does not contain session data.");
                    }

                    data.EnsureCollections();
                    return data;
                }
            }
            catch (Exception exception) when (
                exception is SerializationException ||
                exception is XmlException)
            {
                throw new AgentSessionDataException(
                    "The agent session JSON file could not be read. Check that it contains valid tracker data.",
                    StoragePath,
                    exception);
            }
        }

        public void Save(AgentSessionData data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            Validate(data);
            string directory = Path.GetDirectoryName(StoragePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            data.EnsureCollections();
            string temporaryPath = StoragePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    _serializer.WriteObject(stream, data);
                    stream.Flush(true);
                }

                if (File.Exists(StoragePath))
                {
                    File.Replace(temporaryPath, StoragePath, null);
                }
                else
                {
                    File.Move(temporaryPath, StoragePath);
                }
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }

        private static void Validate(AgentSessionData data)
        {
            data.EnsureCollections();

            foreach (AgentProject project in data.Projects)
            {
                if (project != null && !Enum.IsDefined(typeof(ProjectStatus), project.Status))
                {
                    throw new ArgumentException("Project data contains an invalid status.", nameof(data));
                }
            }

            foreach (AgentTask task in data.Tasks)
            {
                if (task != null && !Enum.IsDefined(typeof(AgentTaskStatus), task.Status))
                {
                    throw new ArgumentException("Task data contains an invalid status.", nameof(data));
                }
            }

            foreach (AgentSessionRecord session in data.Sessions)
            {
                if (session != null && !Enum.IsDefined(typeof(AgentSessionResult), session.Result))
                {
                    throw new ArgumentException("Session data contains an invalid result.", nameof(data));
                }
            }
        }
    }
}
