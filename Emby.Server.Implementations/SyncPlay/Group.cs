#nullable disable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Extensions;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.SyncPlay;
using MediaBrowser.Controller.SyncPlay.GroupStates;
using MediaBrowser.Controller.SyncPlay.PlaybackRequests;
using MediaBrowser.Controller.SyncPlay.Queue;
using MediaBrowser.Controller.SyncPlay.Requests;
using MediaBrowser.Model.SyncPlay;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.SyncPlay
{
    /// <summary>
    /// Class Group.
    /// </summary>
    /// <remarks>
    /// Class is not thread-safe, external locking is required when accessing methods.
    /// </remarks>
    public class Group : IGroupStateContext
    {
        /// <summary>
        /// The default value of <see cref="GroupWaitTimeout"/>, in milliseconds.
        /// </summary>
        internal const long DefaultGroupWaitTimeout = 30000;

        /// <summary>
        /// The logger.
        /// </summary>
        private readonly ILogger<Group> _logger;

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
        /// The participants, or members of the group, one per SESSION. The same
        /// user on two devices is two members — this is what makes solo
        /// multi-device work.
        /// </summary>
        private readonly Dictionary<string, GroupMember> _participants = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The sessions of the participants, which only carry identifiers.
        /// </summary>
        private readonly Dictionary<string, SessionInfo> _participantSessions = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The users with a pending invite to this private group, with the
        /// time the invite was (re)sent. Only meaningful when
        /// <see cref="Visibility"/> is <see cref="GroupVisibility.Private"/>.
        /// </summary>
        private readonly Dictionary<Guid, DateTime> _invitedUsers = new();

        /// <summary>
        /// The internal group state.
        /// </summary>
        private IGroupState _state;

        /// <summary>
        /// Initializes a new instance of the <see cref="Group" /> class.
        /// </summary>
        /// <param name="loggerFactory">The logger factory.</param>
        /// <param name="userManager">The user manager.</param>
        /// <param name="sessionManager">The session manager.</param>
        /// <param name="libraryManager">The library manager.</param>
        public Group(
            ILoggerFactory loggerFactory,
            IUserManager userManager,
            ISessionManager sessionManager,
            ILibraryManager libraryManager)
        {
            _loggerFactory = loggerFactory;
            _userManager = userManager;
            _sessionManager = sessionManager;
            _libraryManager = libraryManager;
            _logger = loggerFactory.CreateLogger<Group>();

            _state = new IdleGroupState(loggerFactory);
        }

        /// <summary>
        /// Gets the default ping value used for sessions.
        /// </summary>
        /// <value>The default ping.</value>
        public long DefaultPing { get; } = 500;

        /// <summary>
        /// Gets the maximum ping, in milliseconds, accepted from a session.
        /// </summary>
        /// <remarks>
        /// Pings are reported by clients and are scaled into the delays used to schedule playback,
        /// so an unbounded value lets a single session push the whole group's resume point
        /// arbitrarily far out, or overflow the arithmetic entirely. Anything above this is not a
        /// usable measurement for synchronisation.
        /// </remarks>
        /// <value>The maximum ping.</value>
        public long MaxPing { get; } = 10000;

        /// <summary>
        /// Gets the maximum time offset error accepted for dates reported by clients, in milliseconds.
        /// </summary>
        /// <value>The maximum time offset error.</value>
        public long TimeSyncOffset { get; } = 2000;

        /// <summary>
        /// Gets the maximum offset error accepted for position reported by clients, in milliseconds.
        /// </summary>
        /// <value>The maximum offset error.</value>
        public long MaxPlaybackOffset { get; } = 500;

        /// <summary>
        /// Gets the maximum time, in milliseconds, the group waits for its members to report ready.
        /// </summary>
        /// <value>The group-wait timeout.</value>
        internal long GroupWaitTimeout { get; init; } = DefaultGroupWaitTimeout;

        /// <summary>
        /// Gets the <see cref="Environment.TickCount64"/> value at which the group gives up waiting
        /// for its members, or <c>null</c> when it is not waiting for anyone.
        /// </summary>
        /// <value>The group-wait deadline.</value>
        internal long? GroupWaitDeadline { get; private set; }

        /// <summary>
        /// Gets the group identifier.
        /// </summary>
        /// <value>The group identifier.</value>
        public Guid GroupId { get; } = Guid.NewGuid();

        /// <summary>
        /// Gets the date when the group was created.
        /// </summary>
        /// <value>The creation date.</value>
        public DateTime CreatedAt { get; } = DateTime.UtcNow;

        /// <summary>
        /// Gets the group name.
        /// </summary>
        /// <value>The group name.</value>
        public string GroupName { get; private set; }

        /// <summary>
        /// Gets the group visibility. Private groups are hidden from users
        /// who are not the owner, an administrator, a member or invited.
        /// </summary>
        /// <value>The group visibility.</value>
        public GroupVisibility Visibility { get; private set; }

        /// <summary>
        /// Gets the id of the user who created the group.
        /// </summary>
        /// <value>The owner's user id.</value>
        public Guid OwnerUserId { get; private set; }

        /// <summary>
        /// Gets the name of the user who created the group.
        /// </summary>
        /// <value>The owner's user name.</value>
        public string OwnerUserName { get; private set; }

        /// <summary>
        /// Gets the group identifier.
        /// </summary>
        /// <value>The group identifier.</value>
        public PlayQueueManager PlayQueue { get; } = new PlayQueueManager();

        /// <summary>
        /// Gets the runtime ticks of current playing item.
        /// </summary>
        /// <value>The runtime ticks of current playing item.</value>
        public long RunTimeTicks { get; private set; }

        /// <summary>
        /// Gets or sets the position ticks.
        /// </summary>
        /// <value>The position ticks.</value>
        public long PositionTicks { get; set; }

        /// <summary>
        /// Gets or sets the last activity.
        /// </summary>
        /// <value>The last activity.</value>
        public DateTime LastActivity { get; set; }

        /// <summary>
        /// Adds the session to the group.
        /// </summary>
        /// <param name="session">The session.</param>
        private void AddSession(SessionInfo session)
        {
            _participants.TryAdd(
                session.Id,
                new GroupMember(session)
                {
                    Ping = DefaultPing,
                    IsBuffering = false
                });

            _participantSessions[session.Id] = session;
        }

        /// <summary>
        /// Removes the session from the group.
        /// </summary>
        /// <param name="session">The session.</param>
        private void RemoveSession(SessionInfo session)
        {
            _participants.Remove(session.Id);
            _participantSessions.Remove(session.Id);
            UpdateGroupWaitDeadline(false);
        }

        /// <summary>
        /// Filters sessions of this group.
        /// </summary>
        /// <param name="fromId">The current session identifier.</param>
        /// <param name="type">The filtering type.</param>
        /// <returns>The list of sessions matching the filter.</returns>
        private IEnumerable<string> FilterSessions(string fromId, SyncPlayBroadcastType type)
        {
            return type switch
            {
                SyncPlayBroadcastType.CurrentSession => new string[] { fromId },
                SyncPlayBroadcastType.AllGroup => _participants
                    .Values
                    .Select(member => member.SessionId),
                SyncPlayBroadcastType.AllExceptCurrentSession => _participants
                    .Values
                    .Select(member => member.SessionId)
                    .Where(sessionId => !sessionId.Equals(fromId, StringComparison.OrdinalIgnoreCase)),
                SyncPlayBroadcastType.AllReady => _participants
                    .Values
                    .Where(member => !member.IsBuffering)
                    .Select(member => member.SessionId),
                _ => Enumerable.Empty<string>()
            };
        }

        /// <summary>
        /// Checks if a given user can access all items of a given queue, that is,
        /// the user has the required minimum parental access and has access to all required folders.
        /// </summary>
        /// <param name="user">The user.</param>
        /// <param name="queue">The queue.</param>
        /// <returns><c>true</c> if the user can access all the items in the queue, <c>false</c> otherwise.</returns>
        private bool HasAccessToQueue(User user, IReadOnlyList<Guid> queue)
        {
            // Check if queue is empty.
            if (queue is null || queue.Count == 0)
            {
                return true;
            }

            foreach (var itemId in queue)
            {
                var item = _libraryManager.GetItemById(itemId);

                if (item is null || !item.IsVisibleStandalone(user))
                {
                    return false;
                }
            }

            return true;
        }

        private bool AllUsersHaveAccessToQueue(IReadOnlyList<Guid> queue)
        {
            // Check if queue is empty.
            if (queue is null || queue.Count == 0)
            {
                return true;
            }

            // Get list of users.
            var users = _participants
                .Values
                .Select(participant => _userManager.GetUserById(participant.UserId));

            // Find problematic users.
            var usersWithNoAccess = users.Where(user => !HasAccessToQueue(user, queue));

            // All members must be able to access the queue. Members are sessions:
            // the same user on two devices is two members (solo multi-device is a
            // supported use case).
            return !usersWithNoAccess.Any();
        }

        /// <summary>
        /// Broadcasts a heartbeat to all members, keeping idle websocket
        /// connections alive through proxies and giving clients a freshness
        /// signal for their SyncPlay channel.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        public void SendHeartbeat(CancellationToken cancellationToken)
        {
            var anySession = _participantSessions.Values.FirstOrDefault();
            if (anySession is null)
            {
                return;
            }

            var update = new SyncPlayHeartbeatUpdate(GroupId, DateTime.UtcNow);
            SendGroupUpdate(anySession, SyncPlayBroadcastType.AllGroup, update, cancellationToken);
        }

        /// <summary>
        /// Checks if the group is empty.
        /// </summary>
        /// <returns><c>true</c> if the group is empty, <c>false</c> otherwise.</returns>
        public bool IsGroupEmpty() => _participants.Count == 0;

        /// <summary>
        /// Gets the session identifiers of all group members.
        /// </summary>
        /// <returns>The member session identifiers.</returns>
        public IReadOnlyList<string> GetMemberSessionIds() => _participants.Keys.ToList();

        /// <summary>
        /// Initializes the group with the session's info.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public void CreateGroup(SessionInfo session, NewGroupRequest request, CancellationToken cancellationToken)
        {
            GroupName = request.GroupName;
            Visibility = request.Visibility;
            OwnerUserId = session.UserId;
            OwnerUserName = session.UserName;
            AddSession(session);

            var sessionIsPlayingAnItem = session.FullNowPlayingItem is not null;

            RestartCurrentItem();

            if (sessionIsPlayingAnItem)
            {
                var playlist = session.NowPlayingQueue.Select(item => item.Id).ToList();
                PlayQueue.Reset();
                PlayQueue.SetPlaylist(playlist);
                PlayQueue.SetPlayingItemById(session.FullNowPlayingItem.Id);
                RunTimeTicks = session.FullNowPlayingItem.RunTimeTicks ?? 0;
                PositionTicks = session.PlayState.PositionTicks ?? 0;

                // Maintain playstate.
                var waitingState = new WaitingGroupState(_loggerFactory)
                {
                    ResumePlaying = !session.PlayState.IsPaused
                };
                SetState(waitingState);
            }

            var updateSession = new SyncPlayGroupJoinedUpdate(GroupId, GetInfo(isMember: true, selfSession: session));

            SendGroupUpdate(session, SyncPlayBroadcastType.CurrentSession, updateSession, cancellationToken);

            _state.SessionJoined(this, _state.Type, session, cancellationToken);

            _logger.LogInformation("Session {SessionId} created group {GroupId}.", session.Id, GroupId.ToString());
        }

        /// <summary>
        /// Adds the session to the group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public void SessionJoin(SessionInfo session, JoinGroupRequest request, CancellationToken cancellationToken)
        {
            AddSession(session);

            var updateSession = new SyncPlayGroupJoinedUpdate(GroupId, GetInfo(isMember: true, selfSession: session));
            SendGroupUpdate(session, SyncPlayBroadcastType.CurrentSession, updateSession, cancellationToken);

            var updateOthers = new SyncPlayUserJoinedUpdate(GroupId, session.UserName);
            SendGroupUpdate(session, SyncPlayBroadcastType.AllExceptCurrentSession, updateOthers, cancellationToken);

            _state.SessionJoined(this, _state.Type, session, cancellationToken);

            _logger.LogInformation("Session {SessionId} joined group {GroupId}.", session.Id, GroupId.ToString());
        }

        /// <summary>
        /// Restores a session that is already a member of the group (e.g. its
        /// client reloaded) without disturbing the rest of the group. The
        /// client is brought back in sync through the regular ready handshake:
        /// it starts playback, pauses itself and reports ready, and the group
        /// answers with a state-appropriate command for this session only.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public void RestoreSession(SessionInfo session, CancellationToken cancellationToken)
        {
            SetBuffering(session, false);

            var updateSession = new SyncPlayGroupJoinedUpdate(GroupId, GetInfo(isMember: true));
            SendGroupUpdate(session, SyncPlayBroadcastType.CurrentSession, updateSession, cancellationToken);

            var playQueueUpdate = GetPlayQueueUpdate(PlayQueueUpdateReason.NewPlaylist);
            var queueUpdate = new SyncPlayPlayQueueUpdate(GroupId, playQueueUpdate);
            SendGroupUpdate(session, SyncPlayBroadcastType.CurrentSession, queueUpdate, cancellationToken);

            _logger.LogInformation("Session {SessionId} restored in group {GroupId}.", session.Id, GroupId.ToString());
        }

        /// <summary>
        /// Removes the session from the group.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public void SessionLeave(SessionInfo session, LeaveGroupRequest request, CancellationToken cancellationToken)
        {
            _state.SessionLeaving(this, _state.Type, session, cancellationToken);

            RemoveSession(session);

            var updateSession = new SyncPlayGroupLeftUpdate(GroupId, GroupId.ToString());
            SendGroupUpdate(session, SyncPlayBroadcastType.CurrentSession, updateSession, cancellationToken);

            var updateOthers = new SyncPlayUserLeftUpdate(GroupId, session.UserName);
            SendGroupUpdate(session, SyncPlayBroadcastType.AllExceptCurrentSession, updateOthers, cancellationToken);

            _logger.LogInformation("Session {SessionId} left group {GroupId}.", session.Id, GroupId.ToString());
        }

        /// <summary>
        /// Handles the requested action by the session.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <param name="request">The requested action.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public void HandleRequest(SessionInfo session, IGroupPlaybackRequest request, CancellationToken cancellationToken)
        {
            // The server's job is to maintain a consistent state for clients to reference
            // and notify clients of state changes. The actual syncing of media playback
            // happens client side. Clients are aware of the server's time and use it to sync.
            _logger.LogInformation("Session {SessionId} requested {RequestType} in group {GroupId} that is {StateType}.", session.Id, request.Action, GroupId.ToString(), _state.Type);

            // Apply requested changes to this group given its current state.
            // Every request has a slightly different outcome depending on the group's state.
            // There are currently four different group states that accomplish different goals:
            // - Idle: in this state no media is playing and clients should be idle (playback is stopped).
            // - Waiting: in this state the group is waiting for all the clients to be ready to start the playback,
            //      that is, they've either finished loading the media for the first time or they've finished buffering.
            //      Once all clients report to be ready the group's state can change to Playing or Paused.
            // - Playing: clients have some media loaded and playback is unpaused.
            // - Paused: clients have some media loaded but playback is currently paused.
            request.Apply(this, _state, session, cancellationToken);
        }

        /// <summary>
        /// Gets the info about the group for the clients.
        /// </summary>
        /// <param name="isMember">Whether the info is addressed to a session that is a member of this group.</param>
        /// <param name="selfSession">When set, the member entry of this session is flagged.</param>
        /// <returns>The group info for the clients.</returns>
        public GroupInfoDto GetInfo(bool isMember = false, SessionInfo selfSession = null)
        {
            // Participants are DISTINCT usernames for backwards compatibility —
            // a solo multi-device group (same user, several sessions) collapses
            // to one name here. Use Members (per-session GroupMemberDto) for
            // anything needing member identity.
            var participants = _participants.Values.Select(session => session.UserName).Distinct().ToList();
            var members = _participants.Values
                .OrderBy(participant => participant.UserName, StringComparer.OrdinalIgnoreCase)
                .Select(participant => new GroupMemberDto(
                    participant.SessionId,
                    participant.UserName,
                    _participantSessions.TryGetValue(participant.SessionId, out var session) ? session.DeviceName : string.Empty,
                    participant.IsBuffering,
                    participant.IgnoreGroupWait,
                    selfSession is not null && participant.SessionId.Equals(selfSession.Id, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            // Snapshot of what the group is watching, mirroring the position
            // estimate used for play queue updates.
            long currentPositionTicks = PositionTicks;
            var isPlaying = _state.Type.Equals(GroupStateType.Playing);
            if (isPlaying)
            {
                var elapsedTime = DateTime.UtcNow - LastActivity;
                currentPositionTicks += Math.Max(elapsedTime.Ticks, 0);
            }

            var playingItemId = PlayQueue.GetPlayingItemId();
            var playingItem = playingItemId.IsEmpty() ? null : _libraryManager.GetItemById(playingItemId);

            return new GroupInfoDto(GroupId, GroupName, _state.Type, participants, DateTime.UtcNow)
            {
                IsMember = isMember,
                Members = members,
                CreatedAt = CreatedAt,
                PlayingItemId = playingItemId.IsEmpty() ? null : playingItemId,
                PlayingItemName = playingItem?.Name,
                CurrentPositionTicks = currentPositionTicks,
                Visibility = Visibility,
                OwnerUserId = OwnerUserId,
                OwnerUserName = OwnerUserName
            };
        }

        /// <summary>
        /// Checks if a user has access to all content in the play queue.
        /// </summary>
        /// <param name="user">The user.</param>
        /// <returns><c>true</c> if the user can access the play queue; <c>false</c> otherwise.</returns>
        public bool HasAccessToPlayQueue(User user)
        {
            var items = PlayQueue.GetPlaylist().Select(item => item.ItemId).ToList();
            return HasAccessToQueue(user, items);
        }

        /// <summary>
        /// Checks whether the user's sessions include a member of this group.
        /// </summary>
        /// <param name="userId">The user identifier.</param>
        /// <returns><c>true</c> if any of the user's sessions is a member; <c>false</c> otherwise.</returns>
        public bool IsUserMember(Guid userId)
        {
            return _participants.Values.Any(member => member.UserId.Equals(userId));
        }

        /// <summary>
        /// Checks whether the user can see this group in their listings.
        /// Public groups are visible to everyone; private groups only to
        /// the owner, members and invited users (administrators are exempt
        /// by the manager).
        /// </summary>
        /// <param name="user">The user.</param>
        /// <param name="isAdmin">Whether the user is an administrator.</param>
        /// <returns><c>true</c> if the user can see the group; <c>false</c> otherwise.</returns>
        public bool CanUserSee(User user, bool isAdmin)
        {
            if (Visibility == GroupVisibility.Public)
            {
                return true;
            }

            return isAdmin
                || IsOwner(user.Id)
                || IsUserMember(user.Id)
                || IsInvited(user.Id);
        }

        /// <summary>
        /// Checks whether the user can join this group. Mirrors
        /// <see cref="CanUserSee"/>: private groups accept the owner, members
        /// (the refresh/restore path), invited users and administrators.
        /// </summary>
        /// <param name="user">The user.</param>
        /// <param name="isAdmin">Whether the user is an administrator.</param>
        /// <returns><c>true</c> if the user can join the group; <c>false</c> otherwise.</returns>
        public bool CanUserJoin(User user, bool isAdmin)
        {
            return CanUserSee(user, isAdmin);
        }

        /// <summary>
        /// Checks whether the user created this group.
        /// </summary>
        /// <param name="userId">The user identifier.</param>
        /// <returns><c>true</c> if the user owns the group; <c>false</c> otherwise.</returns>
        public bool IsOwner(Guid userId)
        {
            return OwnerUserId.Equals(userId);
        }

        /// <summary>
        /// Checks whether the user holds a pending invite for this group.
        /// </summary>
        /// <param name="userId">The user identifier.</param>
        /// <returns><c>true</c> if there is a pending invite; <c>false</c> otherwise.</returns>
        public bool IsInvited(Guid userId)
        {
            return _invitedUsers.ContainsKey(userId);
        }

        /// <summary>
        /// Creates or refreshes the pending invite for a user.
        /// </summary>
        /// <param name="userId">The invited user's identifier.</param>
        public void AddInvite(Guid userId)
        {
            _invitedUsers[userId] = DateTime.UtcNow;
        }

        /// <summary>
        /// Removes the pending invite for a user, if any.
        /// </summary>
        /// <param name="userId">The invited user's identifier.</param>
        /// <returns><c>true</c> if a pending invite was removed; <c>false</c> otherwise.</returns>
        public bool RemoveInvite(Guid userId)
        {
            return _invitedUsers.Remove(userId);
        }

        /// <inheritdoc />
        public void SetIgnoreGroupWait(SessionInfo session, bool ignoreGroupWait)
        {
            if (_participants.TryGetValue(session.Id, out GroupMember value))
            {
                value.IgnoreGroupWait = ignoreGroupWait;
            }

            UpdateGroupWaitDeadline(false);
        }

        /// <inheritdoc />
        public void SetState(IGroupState state)
        {
            _logger.LogInformation("Group {GroupId} switching from {FromStateType} to {ToStateType}.", GroupId.ToString(), _state.Type, state.Type);
            _state = state;

            if (state.Type != GroupStateType.Waiting)
            {
                GroupWaitDeadline = null;
            }
        }

        /// <inheritdoc />
        public Task SendGroupUpdate<T>(SessionInfo from, SyncPlayBroadcastType type, GroupUpdate<T> message, CancellationToken cancellationToken)
        {
            IEnumerable<Task> GetTasks()
            {
                foreach (var sessionId in FilterSessions(from.Id, type))
                {
                    yield return _sessionManager.SendSyncPlayGroupUpdate(sessionId, message, cancellationToken);
                }
            }

            return Task.WhenAll(GetTasks());
        }

        /// <inheritdoc />
        public Task SendCommand(SessionInfo from, SyncPlayBroadcastType type, SendCommand message, CancellationToken cancellationToken)
        {
            IEnumerable<Task> GetTasks()
            {
                foreach (var sessionId in FilterSessions(from.Id, type))
                {
                    yield return _sessionManager.SendSyncPlayCommand(sessionId, message, cancellationToken);
                }
            }

            return Task.WhenAll(GetTasks());
        }

        /// <inheritdoc />
        public SendCommand NewSyncPlayCommand(SendCommandType type)
        {
            return new SendCommand(
                GroupId,
                PlayQueue.GetPlayingItemPlaylistId(),
                LastActivity,
                type,
                PositionTicks,
                DateTime.UtcNow);
        }

        /// <inheritdoc />
        public long SanitizePositionTicks(long? positionTicks)
        {
            var ticks = positionTicks ?? 0;
            return Math.Clamp(ticks, 0, RunTimeTicks);
        }

        /// <inheritdoc />
        public void UpdatePing(SessionInfo session, long ping)
        {
            if (_participants.TryGetValue(session.Id, out GroupMember value))
            {
                value.Ping = Math.Clamp(ping, 0, MaxPing);
            }
        }

        /// <inheritdoc />
        public long GetHighestPing()
        {
            long max = long.MinValue;
            foreach (var session in _participants.Values)
            {
                max = Math.Max(max, session.Ping);
            }

            // A group with no participants has no ping to report. Returning long.MinValue would
            // overflow the callers that scale this value into ticks, so fall back to the default.
            return max == long.MinValue ? DefaultPing : max;
        }

        /// <inheritdoc />
        public void SetBuffering(SessionInfo session, bool isBuffering)
        {
            if (_participants.TryGetValue(session.Id, out GroupMember value))
            {
                value.IsBuffering = isBuffering;
            }

            UpdateGroupWaitDeadline(false);
        }

        /// <inheritdoc />
        public void SetAllBuffering(bool isBuffering)
        {
            foreach (var session in _participants.Values)
            {
                session.IsBuffering = isBuffering;
            }

            // Resetting the status of every session starts a new waiting period.
            UpdateGroupWaitDeadline(isBuffering);
        }

        /// <inheritdoc />
        public bool IsBuffering()
        {
            foreach (var session in _participants.Values)
            {
                if (session.IsBuffering && !session.IgnoreGroupWait)
                {
                    return true;
                }
            }

            return false;
        }

        /// <inheritdoc />
        public IReadOnlyList<string> GetBufferingMembers()
        {
            var bufferingMembers = new List<string>();
            foreach (var participant in _participants.Values)
            {
                if (participant.IsBuffering && !participant.IgnoreGroupWait)
                {
                    var deviceName = _participantSessions.TryGetValue(participant.SessionId, out var session)
                        ? session.DeviceName
                        : string.Empty;
                    bufferingMembers.Add($"{participant.UserName}@{deviceName}");
                }
            }

            return bufferingMembers;
        }

        /// <inheritdoc />
        public bool SetPlayQueue(IReadOnlyList<Guid> playQueue, int playingItemPosition, long startPositionTicks)
        {
            // Ignore on empty queue or invalid item position.
            if (playQueue.Count == 0 || playingItemPosition >= playQueue.Count || playingItemPosition < 0)
            {
                return false;
            }

            // Check if participants can access the new playing queue.
            if (!AllUsersHaveAccessToQueue(playQueue))
            {
                return false;
            }

            PlayQueue.Reset();
            PlayQueue.SetPlaylist(playQueue);
            PlayQueue.SetPlayingItemByIndex(playingItemPosition);
            var item = _libraryManager.GetItemById(PlayQueue.GetPlayingItemId());
            RunTimeTicks = item.RunTimeTicks ?? 0;
            PositionTicks = startPositionTicks;
            LastActivity = DateTime.UtcNow;

            return true;
        }

        /// <inheritdoc />
        public bool SetPlayingItem(Guid playlistItemId)
        {
            var itemFound = PlayQueue.SetPlayingItemByPlaylistId(playlistItemId);

            if (itemFound)
            {
                var item = _libraryManager.GetItemById(PlayQueue.GetPlayingItemId());
                RunTimeTicks = item.RunTimeTicks ?? 0;
            }
            else
            {
                RunTimeTicks = 0;
            }

            RestartCurrentItem();

            return itemFound;
        }

        /// <inheritdoc />
        public void ClearPlayQueue(bool clearPlayingItem)
        {
            PlayQueue.ClearPlaylist(clearPlayingItem);
            if (clearPlayingItem)
            {
                RestartCurrentItem();
            }
        }

        /// <inheritdoc />
        public bool RemoveFromPlayQueue(IReadOnlyList<Guid> playlistItemIds)
        {
            var playingItemRemoved = PlayQueue.RemoveFromPlaylist(playlistItemIds);
            if (playingItemRemoved)
            {
                var itemId = PlayQueue.GetPlayingItemId();
                if (!itemId.IsEmpty())
                {
                    var item = _libraryManager.GetItemById(itemId);
                    RunTimeTicks = item.RunTimeTicks ?? 0;
                }
                else
                {
                    RunTimeTicks = 0;
                }

                RestartCurrentItem();
            }

            return playingItemRemoved;
        }

        /// <inheritdoc />
        public bool MoveItemInPlayQueue(Guid playlistItemId, int newIndex)
        {
            return PlayQueue.MovePlaylistItem(playlistItemId, newIndex);
        }

        /// <inheritdoc />
        public bool AddToPlayQueue(IReadOnlyList<Guid> newItems, GroupQueueMode mode)
        {
            // Ignore on empty list.
            if (newItems.Count == 0)
            {
                return false;
            }

            // Check if participants can access the new playing queue.
            if (!AllUsersHaveAccessToQueue(newItems))
            {
                return false;
            }

            if (mode.Equals(GroupQueueMode.QueueNext))
            {
                PlayQueue.QueueNext(newItems);
            }
            else
            {
                PlayQueue.Queue(newItems);
            }

            return true;
        }

        /// <inheritdoc />
        public void RestartCurrentItem()
        {
            PositionTicks = 0;
            LastActivity = DateTime.UtcNow;
        }

        /// <inheritdoc />
        public bool NextItemInQueue()
        {
            var update = PlayQueue.Next();
            if (update)
            {
                var item = _libraryManager.GetItemById(PlayQueue.GetPlayingItemId());
                RunTimeTicks = item.RunTimeTicks ?? 0;
                RestartCurrentItem();
                return true;
            }

            return false;
        }

        /// <inheritdoc />
        public bool PreviousItemInQueue()
        {
            var update = PlayQueue.Previous();
            if (update)
            {
                var item = _libraryManager.GetItemById(PlayQueue.GetPlayingItemId());
                RunTimeTicks = item.RunTimeTicks ?? 0;
                RestartCurrentItem();
                return true;
            }

            return false;
        }

        /// <inheritdoc />
        public void SetRepeatMode(GroupRepeatMode mode)
        {
            PlayQueue.SetRepeatMode(mode);
        }

        /// <inheritdoc />
        public void SetShuffleMode(GroupShuffleMode mode)
        {
            PlayQueue.SetShuffleMode(mode);
        }

        /// <inheritdoc />
        public PlayQueueUpdate GetPlayQueueUpdate(PlayQueueUpdateReason reason)
        {
            var startPositionTicks = PositionTicks;
            var isPlaying = _state.Type.Equals(GroupStateType.Playing);

            if (isPlaying)
            {
                var currentTime = DateTime.UtcNow;
                var elapsedTime = currentTime - LastActivity;
                // Elapsed time is negative if event happens
                // during the delay added to account for latency.
                // In this phase clients haven't started the playback yet.
                // In other words, LastActivity is in the future,
                // when playback unpause is supposed to happen.
                // Adjust ticks only if playback actually started.
                startPositionTicks += Math.Max(elapsedTime.Ticks, 0);
            }

            return new PlayQueueUpdate(
                reason,
                PlayQueue.LastChange,
                PlayQueue.GetPlaylist(),
                PlayQueue.PlayingItemIndex,
                startPositionTicks,
                isPlaying,
                PlayQueue.ShuffleMode,
                PlayQueue.RepeatMode);
        }

        /// <summary>
        /// Stops waiting for the members that have not reported ready and lets the rest of the
        /// group carry on. Does nothing until <see cref="GroupWaitDeadline"/> has passed.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        internal void HandleGroupWaitTimeout(CancellationToken cancellationToken)
        {
            var deadline = GroupWaitDeadline;
            if (deadline is null || deadline > Environment.TickCount64)
            {
                return;
            }

            GroupWaitDeadline = null;

            if (_state is not WaitingGroupState waitingState)
            {
                return;
            }

            var blockingSessions = _participantSessions
                .Values
                .Where(participant => _participants.TryGetValue(participant.Id, out var member)
                    && member.IsBuffering
                    && !member.IgnoreGroupWait)
                .ToList();

            if (blockingSessions.Count == 0)
            {
                return;
            }

            // The recovery below is broadcast to the whole group, so it does not matter which of
            // the sessions that kept the group waiting is the one acting on the group's behalf.
            var session = blockingSessions[0];

            _logger.LogWarning(
                "Group {GroupId} waited {Waited} ms for session(s) {SessionIds} to report ready, giving up.",
                GroupId.ToString(),
                GroupWaitTimeout + Environment.TickCount64 - deadline.Value,
                string.Join(", ", blockingSessions.Select(participant => participant.Id)));

            if (waitingState.ResumePlaying)
            {
                // An unpause request in the waiting state means "start now, ignoring the sessions
                // that are not ready".
                var unpauseRequest = new UnpauseGroupRequest();
                waitingState.HandleRequest(unpauseRequest, this, GroupStateType.Waiting, session, cancellationToken);
                return;
            }

            // The members have been paused for the whole waiting period, so the playback position
            // stays where the wait started.
            SetAllBuffering(false);
            SetState(new PausedGroupState(_loggerFactory));

            var command = NewSyncPlayCommand(SendCommandType.Pause);
            SendCommand(session, SyncPlayBroadcastType.AllGroup, command, cancellationToken);

            var stateUpdate = new GroupStateUpdate(GroupStateType.Paused, PlaybackRequestType.Pause);
            var update = new SyncPlayStateUpdate(GroupId, stateUpdate);
            SendGroupUpdate(session, SyncPlayBroadcastType.AllGroup, update, cancellationToken);
        }

        private void UpdateGroupWaitDeadline(bool startNewWaitingPeriod)
        {
            if (_state.Type != GroupStateType.Waiting || !IsBuffering())
            {
                GroupWaitDeadline = null;
                return;
            }

            // A running deadline covers the waiting period as a whole, so the sessions that keep
            // reporting buffering while they load must not push it back.
            if (GroupWaitDeadline is null || startNewWaitingPeriod)
            {
                GroupWaitDeadline = Environment.TickCount64 + GroupWaitTimeout;
            }
        }
    }
}
