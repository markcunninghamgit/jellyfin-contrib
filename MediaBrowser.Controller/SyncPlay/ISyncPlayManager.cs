#nullable disable

using System;
using System.Collections.Generic;
using System.Threading;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.SyncPlay.Requests;
using MediaBrowser.Model.SyncPlay;

namespace MediaBrowser.Controller.SyncPlay
{
    /// <summary>
    /// Interface ISyncPlayManager.
    /// </summary>
    public interface ISyncPlayManager
    {
        /// <summary>
        /// Creates a new group.
        /// </summary>
        /// <param name="session">The session that's creating the group.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The newly created group.</returns>
        GroupInfoDto NewGroup(SessionInfo session, NewGroupRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Adds the session to a group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if the join was accepted (or refused with the
        /// same websocket error as a public group would produce, e.g. a
        /// missing group or denied library access); <c>false</c> if the join
        /// was refused because the group is private and the user holds no
        /// invite (and is not the owner, an administrator or a member).</returns>
        bool JoinGroup(SessionInfo session, JoinGroupRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Removes the session from a group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        void LeaveGroup(SessionInfo session, LeaveGroupRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Gets list of available groups for a session.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <returns>The list of available groups.</returns>
        List<GroupInfoDto> ListGroups(SessionInfo session, ListGroupsRequest request);

        /// <summary>
        /// Gets available groups for a session by id.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="groupId">The group id.</param>
        /// <returns>The groups or null.</returns>
        GroupInfoDto GetGroup(SessionInfo session, Guid groupId);

        /// <summary>
        /// Handle a request by a session in a group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        void HandleRequest(SessionInfo session, IGroupPlaybackRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Checks whether a user has an active session using SyncPlay. This
        /// counts all of that user's sessions: a user syncing only their own
        /// devices (solo multi-device) is "active" too.
        /// </summary>
        /// <param name="userId">The user identifier to check.</param>
        /// <returns><c>true</c> if the user is using SyncPlay; <c>false</c> otherwise.</returns>
        bool IsUserActive(Guid userId);

        /// <summary>
        /// Invites a user to a private group. Only the group owner or an
        /// administrator may invite.
        /// </summary>
        /// <param name="session">The session inviting.</param>
        /// <param name="groupId">The group identifier.</param>
        /// <param name="userId">The invited user's identifier.</param>
        /// <returns>The result of the operation.</returns>
        SyncPlayInviteResult InviteToGroup(SessionInfo session, Guid groupId, Guid userId);

        /// <summary>
        /// Accepts a pending invite: consumes it and joins the group.
        /// </summary>
        /// <param name="session">The session accepting the invite.</param>
        /// <param name="groupId">The group identifier.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The result of the operation.</returns>
        SyncPlayInviteResult AcceptInvite(SessionInfo session, Guid groupId, CancellationToken cancellationToken);

        /// <summary>
        /// Declines a pending invite: drops it without joining.
        /// </summary>
        /// <param name="session">The session declining the invite.</param>
        /// <param name="groupId">The group identifier.</param>
        /// <returns>The result of the operation.</returns>
        SyncPlayInviteResult DeclineInvite(SessionInfo session, Guid groupId);

        /// <summary>
        /// Revokes a pending invite. Only the group owner or an administrator
        /// may revoke.
        /// </summary>
        /// <param name="session">The session revoking the invite.</param>
        /// <param name="groupId">The group identifier.</param>
        /// <param name="userId">The invited user's identifier.</param>
        /// <returns>The result of the operation.</returns>
        SyncPlayInviteResult RevokeInvite(SessionInfo session, Guid groupId, Guid userId);
    }
}
