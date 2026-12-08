namespace MediaBrowser.Model.SyncPlay
{
    /// <summary>
    /// Enum GroupVisibility.
    /// </summary>
    /// <remarks>
    /// <para>Public groups (the default) behave exactly as SyncPlay always has:
    /// every user with access to the group's library can see and join them.
    /// Private groups are invite-only: they are hidden from users who are
    /// neither the owner, an administrator, a member nor invited.</para>
    /// </remarks>
    public enum GroupVisibility
    {
        /// <summary>
        /// The group is visible and joinable by anyone (current behavior).
        /// </summary>
        Public = 0,

        /// <summary>
        /// The group is invite-only: hidden from other users' listings and
        /// not joinable without a pending invite (owner and admin exempt).
        /// </summary>
        Private = 1
    }
}
