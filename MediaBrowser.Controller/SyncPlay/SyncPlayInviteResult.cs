namespace MediaBrowser.Controller.SyncPlay
{
    /// <summary>
    /// Enum SyncPlayInviteResult. The outcome of a group-invite operation,
    /// mapped by the API layer to HTTP status codes.
    /// </summary>
    public enum SyncPlayInviteResult
    {
        /// <summary>
        /// The operation succeeded.
        /// </summary>
        Ok,

        /// <summary>
        /// The group does not exist.
        /// </summary>
        GroupNotFound,

        /// <summary>
        /// The target user does not exist.
        /// </summary>
        UserNotFound,

        /// <summary>
        /// The caller is not allowed to perform the operation
        /// (not the group owner and not an administrator).
        /// </summary>
        NotAllowed,

        /// <summary>
        /// There was no pending invite for the target user.
        /// </summary>
        NoPendingInvite
    }
}
