#nullable disable

using System;

namespace MediaBrowser.Model.SyncPlay
{
    /// <summary>
    /// Class GroupMemberDto.
    /// </summary>
    /// <remarks>
    /// Describes one session's membership of a SyncPlay group. SyncPlay
    /// membership is per session (device), not per user: the same user with
    /// two devices (or a stale second tab) is two distinct members.
    /// </remarks>
    public class GroupMemberDto
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="GroupMemberDto"/> class.
        /// </summary>
        /// <param name="sessionId">The session identifier.</param>
        /// <param name="userName">The user name.</param>
        /// <param name="deviceName">The device name.</param>
        /// <param name="isBuffering">Whether the member is buffering.</param>
        /// <param name="ignoreGroupWait">Whether the member is ignored during group waits.</param>
        /// <param name="isSelf">Whether this member is the session the DTO is addressed to.</param>
        public GroupMemberDto(string sessionId, string userName, string deviceName, bool isBuffering, bool ignoreGroupWait, bool isSelf = false)
        {
            SessionId = sessionId;
            UserName = userName;
            DeviceName = deviceName;
            IsBuffering = isBuffering;
            IgnoreGroupWait = ignoreGroupWait;
            IsSelf = isSelf;
        }

        /// <summary>
        /// Gets the session identifier.
        /// </summary>
        /// <value>The session identifier.</value>
        public string SessionId { get; }

        /// <summary>
        /// Gets the user name.
        /// </summary>
        /// <value>The user name.</value>
        public string UserName { get; }

        /// <summary>
        /// Gets the device name.
        /// </summary>
        /// <value>The device name.</value>
        public string DeviceName { get; }

        /// <summary>
        /// Gets or sets a value indicating whether this member is the session
        /// the DTO was built for. Only meaningful in group listings addressed
        /// to one session.
        /// </summary>
        /// <value><c>true</c> if this member is the requesting session.</value>
        public bool IsSelf { get; set; }

        /// <summary>
        /// Gets a value indicating whether the member is currently buffering
        /// and holding the group in the Waiting state.
        /// </summary>
        /// <value><c>true</c> if the member is buffering.</value>
        public bool IsBuffering { get; }

        /// <summary>
        /// Gets a value indicating whether the member is ignored during
        /// group waits (stopped their player but stayed in the group).
        /// </summary>
        /// <value><c>true</c> if group waits ignore this member.</value>
        public bool IgnoreGroupWait { get; }
    }
}
