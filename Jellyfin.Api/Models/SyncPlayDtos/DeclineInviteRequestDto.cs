using System;

namespace Jellyfin.Api.Models.SyncPlayDtos;

/// <summary>
/// Class DeclineInviteRequestDto.
/// </summary>
public class DeclineInviteRequestDto
{
    /// <summary>
    /// Gets or sets the group identifier.
    /// </summary>
    /// <value>The identifier of the group whose invite to decline.</value>
    public Guid GroupId { get; set; }
}
