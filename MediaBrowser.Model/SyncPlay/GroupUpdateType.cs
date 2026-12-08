namespace MediaBrowser.Model.SyncPlay
{
    /// <summary>
    /// Enum GroupUpdateType.
    /// </summary>
    public enum GroupUpdateType
    {
        /// <summary>
        /// The user-joined update. Tells members of a group about a new member.
        /// Membership is per session: in a single-user multi-device group the
        /// new member may be the same person on another device.
        /// </summary>
        UserJoined,

        /// <summary>
        /// The user-left update. Tells members of a group that a member
        /// (session) left.
        /// </summary>
        UserLeft,

        /// <summary>
        /// The group-joined update. Tells a session that the group has been joined.
        /// </summary>
        GroupJoined,

        /// <summary>
        /// The group-left update. Tells a session that the group has been left.
        /// </summary>
        GroupLeft,

        /// <summary>
        /// The group-state update. Tells members of the group that the state changed.
        /// </summary>
        StateUpdate,

        /// <summary>
        /// The play-queue update. Tells a session the playing queue of the group.
        /// </summary>
        PlayQueue,

        /// <summary>
        /// The not-in-group error. Tells a session that it doesn't belong to a group.
        /// </summary>
        NotInGroup,

        /// <summary>
        /// The group-does-not-exist error. Sent when trying to join a non-existing group.
        /// </summary>
        GroupDoesNotExist,

        /// <summary>
        /// The library-access-denied error. Sent when a user tries to join a group without required access to the library.
        /// </summary>
        LibraryAccessDenied,

        /// <summary>
        /// The heartbeat. Sent periodically to all members of a group so idle
        /// websocket connections survive proxies and clients can detect drops.
        /// </summary>
        Heartbeat,

        /// <summary>
        /// The group-access-denied error. Sent when a session tries to join a
        /// private group without a pending invite (and without being the
        /// owner, an administrator or a member).
        /// </summary>
        GroupAccessDenied,

        /// <summary>
        /// The invite-received update. Tells all sessions of a user that they
        /// have been invited to a (private) group. The data is the group info.
        /// </summary>
        InviteReceived
    }
}
