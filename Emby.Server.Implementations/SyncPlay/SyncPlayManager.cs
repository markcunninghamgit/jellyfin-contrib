#nullable disable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Controller.SyncPlay.Requests;
using MediaBrowser.Model.SyncPlay;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.SyncPlay
{
    /// <summary>
    /// Class SyncPlayManager.
    /// </summary>
    public class SyncPlayManager : ISyncPlayManager, IDisposable
    {
        /// <summary>
        /// How often, in milliseconds, the groups are checked for a spent wait deadline.
        /// </summary>
        private const int GroupWaitSweepInterval = 1000;

        /// <summary>
        /// How often, in milliseconds, a heartbeat is broadcast to group members.
        /// </summary>
        /// <remarks>
        /// Chosen to stay well below common proxy idle timeouts (e.g. Cloudflare's
        /// ~100 seconds for proxied websockets).
        /// </remarks>
        private const int HeartbeatInterval = 30000;

        /// <summary>
        /// The environment variable selecting the idle-member sweep preset:
        /// "aggressive" (60 s grace, 15 s interval), "balanced" (180 s grace,
        /// 60 s interval, the default) or "relaxed" (600 s grace, 120 s interval).
        /// </summary>
        private const string SweepPresetEnv = "JELLYFIN_SYNCPLAY_SWEEP_PRESET";

        /// <summary>
        /// The environment variable overriding the idle-member grace period, in seconds.
        /// </summary>
        private const string IdleMemberGraceSecondsEnv = "JELLYFIN_SYNCPLAY_IDLE_GRACE_SECONDS";

        /// <summary>
        /// The environment variable overriding the idle-member sweep interval, in seconds.
        /// </summary>
        private const string IdleMemberSweepIntervalSecondsEnv = "JELLYFIN_SYNCPLAY_SWEEP_INTERVAL_SECONDS";

        /// <summary>
        /// The interval of the idle-member sweep, in milliseconds.
        /// Configurable at startup: <see cref="IdleMemberSweepIntervalSecondsEnv"/>
        /// overrides the preset value.
        /// </summary>
        private static readonly int IdleMemberSweepInterval = GetSweepInterval();

        /// <summary>
        /// The grace period, in seconds, after which a group member whose
        /// session has no live connection (e.g. died silently behind a
        /// proxy, so the server never saw a disconnect) is removed from its
        /// group. Must exceed any client's reconnect/rejoin window; page
        /// refreshes re-attach within seconds. Configurable at startup via
        /// <see cref="IdleMemberGraceSecondsEnv"/> or the sweep preset.
        /// </summary>
        private static readonly int IdleMemberGraceSeconds = GetIdleMemberGraceSeconds();

        /// <summary>
        /// The logger.
        /// </summary>
        private readonly ILogger<SyncPlayManager> _logger;

        /// <summary>
        /// The logger factory.
        /// </summary>
        private readonly ILoggerFactory _loggerFactory;

        /// <summary>
        /// The user manager.
        /// </summary>
        private readonly IUserManager _userManager;

        /// <summary>
        /// The session manager.
        /// </summary>
        private readonly ISessionManager _sessionManager;

        /// <summary>
        /// The library manager.
        /// </summary>
        private readonly ILibraryManager _libraryManager;

        /// <summary>
        /// The map between users and counter of active sessions. Used only by
        /// the dashboard IsUserActive check, never for group membership
        /// (membership is per session, see <see cref="GroupMember"/>).
        /// </summary>
        private readonly ConcurrentDictionary<Guid, int> _activeUsers =
            new ConcurrentDictionary<Guid, int>();

        /// <summary>
        /// The map between sessions and groups.
        /// </summary>
        private readonly ConcurrentDictionary<string, Group> _sessionToGroupMap =
            new ConcurrentDictionary<string, Group>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The groups.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, Group> _groups =
            new ConcurrentDictionary<Guid, Group>();

        /// <summary>
        /// Lock used for accessing multiple groups at once.
        /// </summary>
        /// <remarks>
        /// This lock has priority on locks made on <see cref="Group"/>.
        /// </remarks>
        private readonly Lock _groupsLock = new();

        /// <summary>
        /// The timer that watches the groups' wait deadlines, running only while there are groups.
        /// </summary>
        private readonly Timer _groupWaitTimer;

        /// <summary>
        /// The timer that broadcasts heartbeats to group members, running only while there are groups.
        /// </summary>
        private readonly Timer _heartbeatTimer;

        /// <summary>
        /// The timer that removes group members whose sessions have had no
        /// live connection for <see cref="IdleMemberGraceSeconds"/>, running
        /// only while there are groups.
        /// </summary>
        private readonly Timer _idleMemberTimer;

        /// <summary>
        /// The map between session identifiers and the first time their
        /// session was seen without a live connection.
        /// </summary>
        private readonly Dictionary<string, DateTime> _idleSince = new(StringComparer.OrdinalIgnoreCase);

        private bool _disposed = false;

        /// <summary>
        /// Initializes a new instance of the <see cref="SyncPlayManager" /> class.
        /// </summary>
        /// <param name="loggerFactory">The logger factory.</param>
        /// <param name="userManager">The user manager.</param>
        /// <param name="sessionManager">The session manager.</param>
        /// <param name="libraryManager">The library manager.</param>
        public SyncPlayManager(
            ILoggerFactory loggerFactory,
            IUserManager userManager,
            ISessionManager sessionManager,
            ILibraryManager libraryManager)
        {
            _loggerFactory = loggerFactory;
            _userManager = userManager;
            _sessionManager = sessionManager;
            _libraryManager = libraryManager;
            _logger = loggerFactory.CreateLogger<SyncPlayManager>();
            _logger.LogInformation("SyncPlay idle-member sweep: grace {GraceSeconds} s, interval {IntervalSeconds} s (preset '{Preset}').", IdleMemberGraceSeconds, IdleMemberSweepInterval / 1000, Environment.GetEnvironmentVariable(SweepPresetEnv) ?? "balanced");
            _sessionManager.SessionEnded += OnSessionEnded;
            _groupWaitTimer = new Timer(_ => OnGroupWaitTimerTick(), null, Timeout.Infinite, Timeout.Infinite);
            _heartbeatTimer = new Timer(_ => OnHeartbeatTimerTick(), null, Timeout.Infinite, Timeout.Infinite);
            _idleMemberTimer = new Timer(_ => OnIdleMemberTimerTick(), null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>
        /// Gets the maximum time, in milliseconds, a group waits for its members to report ready.
        /// </summary>
        /// <value>The group-wait timeout.</value>
        internal long GroupWaitTimeout { get; init; } = Group.DefaultGroupWaitTimeout;

        /// <inheritdoc />
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <inheritdoc />
        public GroupInfoDto NewGroup(SessionInfo session, NewGroupRequest request, CancellationToken cancellationToken)
        {
            if (session is null)
            {
                throw new InvalidOperationException("Session is null!");
            }

            if (request is null)
            {
                throw new InvalidOperationException("Request is null!");
            }

            // Locking required to access list of groups.
            lock (_groupsLock)
            {
                // Make sure that session has not joined another group.
                if (_sessionToGroupMap.ContainsKey(session.Id))
                {
                    var leaveGroupRequest = new LeaveGroupRequest();
                    LeaveGroup(session, leaveGroupRequest, cancellationToken);
                }

                var group = new Group(_loggerFactory, _userManager, _sessionManager, _libraryManager)
                {
                    GroupWaitTimeout = GroupWaitTimeout
                };
                _groups[group.GroupId] = group;
                UpdateGroupWaitTimer();

                if (!_sessionToGroupMap.TryAdd(session.Id, group))
                {
                    throw new InvalidOperationException("Could not add session to group!");
                }

                UpdateSessionsCounter(session.UserId, 1);
                group.CreateGroup(session, request, cancellationToken);
                // The creating session IS a member: build the response with
                // the same session context as the GroupJoined update, so
                // IsMember/IsSelf are set instead of defaulting to false.
                return group.GetInfo(isMember: true, selfSession: session);
            }
        }

        /// <inheritdoc />
        public bool JoinGroup(SessionInfo session, JoinGroupRequest request, CancellationToken cancellationToken)
        {
            if (session is null)
            {
                throw new InvalidOperationException("Session is null!");
            }

            if (request is null)
            {
                throw new InvalidOperationException("Request is null!");
            }

            var user = _userManager.GetUserById(session.UserId);

            // Locking required to access list of groups.
            lock (_groupsLock)
            {
                _groups.TryGetValue(request.GroupId, out Group group);

                if (group is null)
                {
                    _logger.LogWarning("Session {SessionId} tried to join group {GroupId} that does not exist.", session.Id, request.GroupId);

                    var error = new SyncPlayGroupDoesNotExistUpdate(Guid.Empty, string.Empty);
                    _sessionManager.SendSyncPlayGroupUpdate(session.Id, error, CancellationToken.None);
                    return true;
                }

                // Group lock required to let other requests end first.
                lock (group)
                {
                    if (!group.HasAccessToPlayQueue(user))
                    {
                        _logger.LogWarning("Session {SessionId} tried to join group {GroupId} but does not have access to some content of the playing queue.", session.Id, group.GroupId.ToString());

                        var error = new SyncPlayLibraryAccessDeniedUpdate(group.GroupId, string.Empty);
                        _sessionManager.SendSyncPlayGroupUpdate(session.Id, error, CancellationToken.None);
                        return true;
                    }

                    if (!group.CanUserJoin(user, IsAdmin(user)))
                    {
                        _logger.LogWarning("Session {SessionId} tried to join private group {GroupId} without an invite.", session.Id, group.GroupId.ToString());

                        var error = new SyncPlayGroupAccessDeniedUpdate(group.GroupId, string.Empty);
                        _sessionManager.SendSyncPlayGroupUpdate(session.Id, error, CancellationToken.None);
                        return false;
                    }

                    JoinGroupLocked(session, group, cancellationToken);
                    return true;
                }
            }
        }

        /// <summary>
        /// Adds the session to a group, or restores it if it is already a
        /// member. The group and list locks must be held by the caller.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="group">The group.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private void JoinGroupLocked(SessionInfo session, Group group, CancellationToken cancellationToken)
        {
            if (_sessionToGroupMap.TryGetValue(session.Id, out var existingGroup))
            {
                if (existingGroup.GroupId.Equals(group.GroupId))
                {
                    // Restore session. The session is already in the group and has already
                    // been counted, so the counter must not be incremented a second time.
                    // Unlike a fresh join, the rest of the group is not disturbed: no
                    // group-wide pause, no waiting on the restored client.
                    group.RestoreSession(session, cancellationToken);
                    return;
                }

                var leaveGroupRequest = new LeaveGroupRequest();
                LeaveGroup(session, leaveGroupRequest, cancellationToken);
            }

            if (!_sessionToGroupMap.TryAdd(session.Id, group))
            {
                throw new InvalidOperationException("Could not add session to group!");
            }

            UpdateSessionsCounter(session.UserId, 1);
            group.SessionJoin(session, new JoinGroupRequest(group.GroupId), cancellationToken);
        }

        /// <inheritdoc />
        public void LeaveGroup(SessionInfo session, LeaveGroupRequest request, CancellationToken cancellationToken)
        {
            if (session is null)
            {
                throw new InvalidOperationException("Session is null!");
            }

            if (request is null)
            {
                throw new InvalidOperationException("Request is null!");
            }

            // Locking required to access list of groups.
            lock (_groupsLock)
            {
                if (_sessionToGroupMap.TryGetValue(session.Id, out var group))
                {
                    // Group lock required to let other requests end first.
                    lock (group)
                    {
                        if (_sessionToGroupMap.TryRemove(session.Id, out var tempGroup))
                        {
                            if (!tempGroup.GroupId.Equals(group.GroupId))
                            {
                                throw new InvalidOperationException("Session was in wrong group!");
                            }
                        }
                        else
                        {
                            throw new InvalidOperationException("Could not remove session from group!");
                        }

                        UpdateSessionsCounter(session.UserId, -1);
                        group.SessionLeave(session, request, cancellationToken);

                        if (group.IsGroupEmpty())
                        {
                            _logger.LogInformation("Group {GroupId} is empty, removing it.", group.GroupId);
                            _groups.Remove(group.GroupId, out _);
                            UpdateGroupWaitTimer();
                        }
                    }
                }
                else
                {
                    _logger.LogWarning("Session {SessionId} does not belong to any group.", session.Id);

                    var error = new SyncPlayNotInGroupUpdate(Guid.Empty, string.Empty);
                    _sessionManager.SendSyncPlayGroupUpdate(session.Id, error, CancellationToken.None);
                }
            }
        }

        /// <inheritdoc />
        public List<GroupInfoDto> ListGroups(SessionInfo session, ListGroupsRequest request)
        {
            if (session is null)
            {
                throw new InvalidOperationException("Session is null!");
            }

            if (request is null)
            {
                throw new InvalidOperationException("Request is null!");
            }

            var user = _userManager.GetUserById(session.UserId);
            var isAdmin = IsAdmin(user);
            List<GroupInfoDto> list = new List<GroupInfoDto>();

            lock (_groupsLock)
            {
                foreach (var (_, group) in _groups)
                {
                    // Locking required as group is not thread-safe.
                    lock (group)
                    {
                        if (group.HasAccessToPlayQueue(user) && group.CanUserSee(user, isAdmin))
                        {
                            var info = group.GetInfo();
                            info.IsMember = _sessionToGroupMap.TryGetValue(session.Id, out var ownGroup)
                                && ownGroup.GroupId.Equals(group.GroupId);
                            info.IsInvited = group.IsInvited(user.Id);
                            MarkSelf(info, session);
                            list.Add(info);
                        }
                    }
                }
            }

            return list;
        }

        /// <inheritdoc />
        public GroupInfoDto GetGroup(SessionInfo session, Guid groupId)
        {
            ArgumentNullException.ThrowIfNull(session);

            var user = _userManager.GetUserById(session.UserId);
            var isAdmin = IsAdmin(user);

            lock (_groupsLock)
            {
                foreach (var (_, group) in _groups)
                {
                    // Locking required as group is not thread-safe.
                    lock (group)
                    {
                        if (group.GroupId.Equals(groupId) && group.HasAccessToPlayQueue(user) && group.CanUserSee(user, isAdmin))
                        {
                            var info = group.GetInfo();
                            info.IsMember = _sessionToGroupMap.TryGetValue(session.Id, out var ownGroup)
                                && ownGroup.GroupId.Equals(group.GroupId);
                            info.IsInvited = group.IsInvited(user.Id);
                            MarkSelf(info, session);
                            return info;
                        }
                    }
                }
            }

            return null;
        }

        /// <inheritdoc />
        public void HandleRequest(SessionInfo session, IGroupPlaybackRequest request, CancellationToken cancellationToken)
        {
            if (session is null)
            {
                throw new InvalidOperationException("Session is null!");
            }

            if (request is null)
            {
                throw new InvalidOperationException("Request is null!");
            }

            if (_sessionToGroupMap.TryGetValue(session.Id, out var group))
            {
                // Group lock required as Group is not thread-safe.
                lock (group)
                {
                    // Make sure that session still belongs to this group. The lookup can fail
                    // outright when the session left while this request was waiting on the group
                    // lock, which is exactly the case this re-check exists to catch.
                    if (!_sessionToGroupMap.TryGetValue(session.Id, out var checkGroup)
                        || !checkGroup.GroupId.Equals(group.GroupId))
                    {
                        // Drop request.
                        return;
                    }

                    // Drop request if group is empty.
                    if (group.IsGroupEmpty())
                    {
                        return;
                    }

                    // Apply requested changes to group.
                    group.HandleRequest(session, request, cancellationToken);
                }
            }
            else
            {
                _logger.LogWarning("Session {SessionId} does not belong to any group.", session.Id);

                var error = new SyncPlayNotInGroupUpdate(Guid.Empty, string.Empty);
                _sessionManager.SendSyncPlayGroupUpdate(session.Id, error, CancellationToken.None);
            }
        }

        /// <inheritdoc />
        public bool IsUserActive(Guid userId)
        {
            if (_activeUsers.TryGetValue(userId, out var sessionsCounter))
            {
                return sessionsCounter > 0;
            }

            return false;
        }

        /// <inheritdoc />
        public SyncPlayInviteResult InviteToGroup(SessionInfo session, Guid groupId, Guid userId)
        {
            ArgumentNullException.ThrowIfNull(session);

            lock (_groupsLock)
            {
                if (!_groups.TryGetValue(groupId, out Group group))
                {
                    return SyncPlayInviteResult.GroupNotFound;
                }

                // Group lock required as group is not thread-safe.
                lock (group)
                {
                    if (!group.IsOwner(session.UserId) && !IsAdmin(_userManager.GetUserById(session.UserId)))
                    {
                        _logger.LogWarning("Session {SessionId} tried to invite user {UserId} to group {GroupId} but is not the owner.", session.Id, userId.ToString(), group.GroupId.ToString());
                        return SyncPlayInviteResult.NotAllowed;
                    }

                    var invitedUser = _userManager.GetUserById(userId);
                    if (invitedUser is null)
                    {
                        return SyncPlayInviteResult.UserNotFound;
                    }

                    group.AddInvite(userId);
                    _logger.LogInformation("Session {SessionId} invited user {UserId} to group {GroupId}.", session.Id, invitedUser.Username, group.GroupId.ToString());

                    // Notify all sessions of the invited user.
                    var update = new SyncPlayInviteReceivedUpdate(group.GroupId, group.GetInfo());
                    foreach (var targetSession in _sessionManager.Sessions.Where(s => s.UserId.Equals(userId)))
                    {
                        _sessionManager.SendSyncPlayGroupUpdate(targetSession.Id, update, CancellationToken.None);
                    }

                    return SyncPlayInviteResult.Ok;
                }
            }
        }

        /// <inheritdoc />
        public SyncPlayInviteResult AcceptInvite(SessionInfo session, Guid groupId, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(session);

            var user = _userManager.GetUserById(session.UserId);

            lock (_groupsLock)
            {
                if (!_groups.TryGetValue(groupId, out Group group))
                {
                    return SyncPlayInviteResult.GroupNotFound;
                }

                // Group lock required to let other requests end first.
                lock (group)
                {
                    if (!group.IsInvited(session.UserId))
                    {
                        return SyncPlayInviteResult.NoPendingInvite;
                    }

                    if (!group.HasAccessToPlayQueue(user))
                    {
                        // Same refusal as a regular join: the invite stays
                        // pending so the user can retry once they have
                        // access to the group's library.
                        _logger.LogWarning("Session {SessionId} accepted an invite to group {GroupId} but does not have access to some content of the playing queue.", session.Id, group.GroupId.ToString());

                        var error = new SyncPlayLibraryAccessDeniedUpdate(group.GroupId, string.Empty);
                        _sessionManager.SendSyncPlayGroupUpdate(session.Id, error, CancellationToken.None);
                        return SyncPlayInviteResult.Ok;
                    }

                    JoinGroupLocked(session, group, cancellationToken);
                    group.RemoveInvite(session.UserId);
                    return SyncPlayInviteResult.Ok;
                }
            }
        }

        /// <inheritdoc />
        public SyncPlayInviteResult DeclineInvite(SessionInfo session, Guid groupId)
        {
            ArgumentNullException.ThrowIfNull(session);

            lock (_groupsLock)
            {
                if (!_groups.TryGetValue(groupId, out Group group))
                {
                    return SyncPlayInviteResult.GroupNotFound;
                }

                // Group lock required as group is not thread-safe.
                lock (group)
                {
                    if (!group.RemoveInvite(session.UserId))
                    {
                        return SyncPlayInviteResult.NoPendingInvite;
                    }

                    _logger.LogInformation("Session {SessionId} declined the invite to group {GroupId}.", session.Id, group.GroupId.ToString());
                    return SyncPlayInviteResult.Ok;
                }
            }
        }

        /// <inheritdoc />
        public SyncPlayInviteResult RevokeInvite(SessionInfo session, Guid groupId, Guid userId)
        {
            ArgumentNullException.ThrowIfNull(session);

            lock (_groupsLock)
            {
                if (!_groups.TryGetValue(groupId, out Group group))
                {
                    return SyncPlayInviteResult.GroupNotFound;
                }

                // Group lock required as group is not thread-safe.
                lock (group)
                {
                    if (!group.IsOwner(session.UserId) && !IsAdmin(_userManager.GetUserById(session.UserId)))
                    {
                        _logger.LogWarning("Session {SessionId} tried to revoke an invite in group {GroupId} but is not the owner.", session.Id, group.GroupId.ToString());
                        return SyncPlayInviteResult.NotAllowed;
                    }

                    if (!group.RemoveInvite(userId))
                    {
                        return SyncPlayInviteResult.NoPendingInvite;
                    }

                    _logger.LogInformation("Session {SessionId} revoked the invite of user {UserId} to group {GroupId}.", session.Id, userId.ToString(), group.GroupId.ToString());
                    return SyncPlayInviteResult.Ok;
                }
            }
        }

        /// <summary>
        /// Checks whether a user is an administrator.
        /// </summary>
        /// <param name="user">The user.</param>
        /// <returns><c>true</c> if the user is an administrator; <c>false</c> otherwise.</returns>
        private static bool IsAdmin(User user)
        {
            return user is not null && user.HasPermission(PermissionKind.IsAdministrator);
        }

        /// <summary>
        /// Releases unmanaged and optionally managed resources.
        /// </summary>
        /// <param name="disposing"><c>true</c> to release both managed and unmanaged resources; <c>false</c> to release only unmanaged resources.</param>
        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
            {
                return;
            }

            _sessionManager.SessionEnded -= OnSessionEnded;

            lock (_groupsLock)
            {
                _disposed = true;
                _groupWaitTimer.Dispose();
                _heartbeatTimer.Dispose();
                _idleMemberTimer.Dispose();
            }
        }

        private static int GetIdleMemberGraceSeconds()
        {
            var preset = Environment.GetEnvironmentVariable(SweepPresetEnv);
            var grace = preset?.ToLowerInvariant() switch
            {
                "aggressive" => 60,
                "relaxed" => 600,
                _ => 180
            };

            if (int.TryParse(Environment.GetEnvironmentVariable(IdleMemberGraceSecondsEnv), out var overrideSeconds)
                && overrideSeconds > 0)
            {
                grace = overrideSeconds;
            }

            return grace;
        }

        private static int GetSweepInterval()
        {
            var preset = Environment.GetEnvironmentVariable(SweepPresetEnv);
            var interval = preset?.ToLowerInvariant() switch
            {
                "aggressive" => 15,
                "relaxed" => 120,
                _ => 60
            };

            if (int.TryParse(Environment.GetEnvironmentVariable(IdleMemberSweepIntervalSecondsEnv), out var overrideSeconds)
                && overrideSeconds > 0)
            {
                interval = overrideSeconds;
            }

            return interval * 1000;
        }

        private void UpdateGroupWaitTimer()
        {
            if (_disposed)
            {
                return;
            }

            var interval = _groups.IsEmpty ? Timeout.Infinite : GroupWaitSweepInterval;
            _groupWaitTimer.Change(interval, interval);

            var heartbeatInterval = _groups.IsEmpty ? Timeout.Infinite : HeartbeatInterval;
            _heartbeatTimer.Change(heartbeatInterval, heartbeatInterval);

            var sweepInterval = _groups.IsEmpty ? Timeout.Infinite : IdleMemberSweepInterval;
            _idleMemberTimer.Change(sweepInterval, sweepInterval);
        }

        private void OnGroupWaitTimerTick()
        {
            try
            {
                lock (_groupsLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    foreach (var (_, group) in _groups)
                    {
                        // Group lock required as Group is not thread-safe.
                        lock (group)
                        {
                            group.HandleGroupWaitTimeout(CancellationToken.None);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while recovering SyncPlay groups from a timed out wait.");
            }
        }

        private void OnHeartbeatTimerTick()
        {
            try
            {
                lock (_groupsLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    foreach (var (_, group) in _groups)
                    {
                        // Group lock required as group is not thread-safe.
                        lock (group)
                        {
                            group.SendHeartbeat(CancellationToken.None);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while broadcasting SyncPlay heartbeats.");
            }
        }

        private void OnSessionEnded(object sender, SessionEventArgs e)
        {
            var session = e.SessionInfo;

            lock (_idleSince)
            {
                _idleSince.Remove(session.Id);
            }

            if (_sessionToGroupMap.TryGetValue(session.Id, out _))
            {
                var leaveGroupRequest = new LeaveGroupRequest();
                LeaveGroup(session, leaveGroupRequest, CancellationToken.None);
            }
        }

        /// <summary>
        /// Removes group members whose sessions have had no live connection
        /// for <see cref="IdleMemberGraceSeconds"/>. A client that dies
        /// silently behind a proxy (no FIN/RST ever reaches the server) or
        /// joins via REST without ever attaching a socket would otherwise
        /// keep its membership - and its group - alive forever.
        /// </summary>
        private void OnIdleMemberTimerTick()
        {
            try
            {
                List<(Group Group, string SessionId)> expired;
                lock (_groupsLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    expired = new List<(Group, string)>();
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (_, group) in _groups)
                    {
                        // Group lock required as group is not thread-safe.
                        lock (group)
                        {
                            foreach (var sessionId in group.GetMemberSessionIds())
                            {
                                seen.Add(sessionId);
                                var session = _sessionManager.Sessions.FirstOrDefault(s => s.Id.Equals(sessionId, StringComparison.OrdinalIgnoreCase));
                                var live = session?.SessionControllers.Any(controller => controller.IsSessionActive) ?? false;
                                if (live)
                                {
                                    lock (_idleSince)
                                    {
                                        _idleSince.Remove(sessionId);
                                    }

                                    continue;
                                }

                                DateTime since;
                                lock (_idleSince)
                                {
                                    if (!_idleSince.TryGetValue(sessionId, out since))
                                    {
                                        // A session that never had a controller at all counts
                                        // as idle from the moment it joined.
                                        since = _idleSince[sessionId] = DateTime.UtcNow;
                                    }
                                }

                                if ((DateTime.UtcNow - since).TotalSeconds >= IdleMemberGraceSeconds)
                                {
                                    expired.Add((group, sessionId));
                                }
                            }
                        }
                    }

                    // Drop tracking entries for sessions no longer in any group.
                    lock (_idleSince)
                    {
                        foreach (var sessionId in _idleSince.Keys.ToList())
                        {
                            if (!seen.Contains(sessionId))
                            {
                                _idleSince.Remove(sessionId);
                            }
                        }
                    }
                }

                foreach (var (group, sessionId) in expired)
                {
                    var session = _sessionManager.Sessions.FirstOrDefault(s => s.Id.Equals(sessionId, StringComparison.OrdinalIgnoreCase));
                    if (session is null)
                    {
                        continue;
                    }

                    _logger.LogInformation("Session {SessionId} ({UserName}@{Device}) had no live connection for {Seconds} seconds; removing from group {GroupName}.", session.Id, session.UserName, session.DeviceName, IdleMemberGraceSeconds, group.GroupName);
                    lock (_idleSince)
                    {
                        _idleSince.Remove(sessionId);
                    }

                    var leaveGroupRequest = new LeaveGroupRequest();
                    LeaveGroup(session, leaveGroupRequest, CancellationToken.None);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while sweeping idle SyncPlay group members.");
            }
        }

        /// <summary>
        /// Flags the member entry belonging to the requesting session in a group info DTO.
        /// </summary>
        /// <param name="info">The group info.</param>
        /// <param name="session">The session the info was built for.</param>
        private static void MarkSelf(GroupInfoDto info, SessionInfo session)
        {
            foreach (var member in info.Members)
            {
                if (member.SessionId.Equals(session.Id, StringComparison.OrdinalIgnoreCase))
                {
                    member.IsSelf = true;
                    break;
                }
            }
        }

        private void UpdateSessionsCounter(Guid userId, int toAdd)
        {
            // Update sessions counter.
            var newSessionsCounter = _activeUsers.AddOrUpdate(
                userId,
                toAdd,
                (_, sessionsCounter) => sessionsCounter + toAdd);

            // Should never happen.
            if (newSessionsCounter < 0)
            {
                throw new InvalidOperationException("Sessions counter is negative!");
            }

            // Clean record if user has no more active sessions.
            if (newSessionsCounter == 0)
            {
                _activeUsers.TryRemove(new KeyValuePair<Guid, int>(userId, newSessionsCounter));
            }
        }
    }
}
