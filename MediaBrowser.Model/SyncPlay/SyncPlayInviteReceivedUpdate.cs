using System;
using System.ComponentModel;

namespace MediaBrowser.Model.SyncPlay;

/// <inheritdoc />
public class SyncPlayInviteReceivedUpdate : GroupUpdate<GroupInfoDto>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SyncPlayInviteReceivedUpdate" /> class.
    /// </summary>
    /// <param name="groupId">The groupId.</param>
    /// <param name="data">The data.</param>
    public SyncPlayInviteReceivedUpdate(Guid groupId, GroupInfoDto data) : base(groupId, data)
    {
    }

    /// <inheritdoc />
    [DefaultValue(GroupUpdateType.InviteReceived)]
    public override GroupUpdateType Type => GroupUpdateType.InviteReceived;
}
