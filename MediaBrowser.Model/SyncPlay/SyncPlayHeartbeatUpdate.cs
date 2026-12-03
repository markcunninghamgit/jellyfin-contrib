using System;
using System.ComponentModel;

namespace MediaBrowser.Model.SyncPlay;

/// <inheritdoc />
public class SyncPlayHeartbeatUpdate : GroupUpdate<DateTime>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SyncPlayHeartbeatUpdate"/> class.
    /// </summary>
    /// <param name="groupId">The groupId.</param>
    /// <param name="data">The server time of the heartbeat.</param>
    public SyncPlayHeartbeatUpdate(Guid groupId, DateTime data) : base(groupId, data)
    {
    }

    /// <inheritdoc />
    [DefaultValue(GroupUpdateType.Heartbeat)]
    public override GroupUpdateType Type => GroupUpdateType.Heartbeat;
}
