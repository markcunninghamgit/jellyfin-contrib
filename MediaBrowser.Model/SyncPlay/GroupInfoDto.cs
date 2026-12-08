using System;
using System.Collections.Generic;

namespace MediaBrowser.Model.SyncPlay
{
    /// <summary>
    /// Class GroupInfoDto.
    /// </summary>
    public class GroupInfoDto
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="GroupInfoDto"/> class.
        /// </summary>
        /// <param name="groupId">The group identifier.</param>
        /// <param name="groupName">The group name.</param>
        /// <param name="state">The group state.</param>
        /// <param name="participants">The participants.</param>
        /// <param name="lastUpdatedAt">The date when this DTO has been created.</param>
        public GroupInfoDto(Guid groupId, string groupName, GroupStateType state, IReadOnlyList<string> participants, DateTime lastUpdatedAt)
        {
            GroupId = groupId;
            GroupName = groupName;
            State = state;
            Participants = participants;
            LastUpdatedAt = lastUpdatedAt;
        }

        /// <summary>
        /// Gets the group identifier.
        /// </summary>
        /// <value>The group identifier.</value>
        public Guid GroupId { get; }

        /// <summary>
        /// Gets the group name.
        /// </summary>
        /// <value>The group name.</value>
        public string GroupName { get; }

        /// <summary>
        /// Gets the group state.
        /// </summary>
        /// <value>The group state.</value>
        public GroupStateType State { get; }

        /// <summary>
        /// Gets the participants, as distinct usernames. Membership is per
        /// session (see Members): the same user with two devices appears once
        /// here and twice in Members.
        /// </summary>
        /// <value>The participants.</value>
        public IReadOnlyList<string> Participants { get; }

        /// <summary>
        /// Gets the date when this DTO has been created.
        /// </summary>
        /// <value>The date when this DTO has been created.</value>
        public DateTime LastUpdatedAt { get; }

        /// <summary>
        /// Gets or sets a value indicating whether the session this DTO was built for
        /// is a member of the group. Only meaningful in responses addressed to one
        /// session (e.g. group listings); false when unset.
        /// </summary>
        /// <value><c>true</c> if the requesting session is a member of this group.</value>
        public bool IsMember { get; set; }

        /// <summary>
        /// Gets or sets the members of the group, one entry per session.
        /// </summary>
        /// <value>The members, one per session.</value>
        public IReadOnlyList<GroupMemberDto> Members { get; set; } = Array.Empty<GroupMemberDto>();

        /// <summary>
        /// Gets or sets the date when the group was created.
        /// </summary>
        /// <value>The creation date.</value>
        public DateTime CreatedAt { get; set; }

        /// <summary>
        /// Gets or sets the id of the currently playing item, if any.
        /// </summary>
        /// <value>The playing item id.</value>
        public Guid? PlayingItemId { get; set; }

        /// <summary>
        /// Gets or sets the name of the currently playing item, if any.
        /// </summary>
        /// <value>The playing item name.</value>
        public string? PlayingItemName { get; set; }

        /// <summary>
        /// Gets or sets the estimated current playback position, in ticks.
        /// </summary>
        /// <value>The current position, in ticks.</value>
        public long CurrentPositionTicks { get; set; }

        /// <summary>
        /// Gets or sets the visibility of the group.
        /// </summary>
        /// <value><see cref="GroupVisibility.Public"/> (default) or <see cref="GroupVisibility.Private"/>.</value>
        public GroupVisibility Visibility { get; set; }

        /// <summary>
        /// Gets or sets the id of the user who created the group.
        /// </summary>
        /// <value>The owner's user id.</value>
        public Guid OwnerUserId { get; set; }

        /// <summary>
        /// Gets or sets the name of the user who created the group.
        /// </summary>
        /// <value>The owner's user name.</value>
        public string? OwnerUserName { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the user this DTO was built
        /// for holds a pending invite for this group. Only meaningful in
        /// responses addressed to one session (e.g. group listings); false
        /// when unset.
        /// </summary>
        /// <value><c>true</c> if the requesting user is invited to this group.</value>
        public bool IsInvited { get; set; }
    }
}
