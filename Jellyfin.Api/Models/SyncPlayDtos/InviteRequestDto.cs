using System;

namespace Jellyfin.Api.Models.SyncPlayDtos;

/// <summary>
/// Class InviteRequestDto.
/// </summary>
public class InviteRequestDto
{
    /// <summary>
    /// Gets or sets the group identifier.
    /// </summary>
    /// <value>The identifier of the group to invite to.</value>
    public Guid GroupId { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the user to invite.
    /// </summary>
    /// <value>The identifier of the invited user.</value>
    public Guid UserId { get; set; }
}
