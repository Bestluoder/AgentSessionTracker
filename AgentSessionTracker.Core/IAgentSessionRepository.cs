namespace AgentSessionTracker.Core
{
    public interface IAgentSessionRepository
    {
        AgentSessionData Load();

        void Save(AgentSessionData data);
    }
}
