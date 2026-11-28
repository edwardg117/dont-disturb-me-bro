namespace DndTray.Core;

/// <summary>The hub's last reported state: whether the sign is lit, whether the radio link to it is healthy, and what changed it.</summary>
public record HubState(bool On, bool LinkHealthy, string Source);
