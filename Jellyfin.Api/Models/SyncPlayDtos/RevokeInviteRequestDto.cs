using System;

namespace Jellyfin.Api.Models.SyncPlayDtos;

/// <summary>
/// Class RevokeInviteRequestDto.
/// </summary>
public class RevokeInviteRequestDto
{
    /// <summary>
    /// Gets or sets the group identifier.
    /// </summary>
    /// <value>The identifier of the group.</value>
    public Guid GroupId { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the user whose invite to revoke.
    /// </summary>
    /// <value>The identifier of the invited user.</value>
    public Guid UserId { get; set; }
}
