using System;
using System.Collections.Generic;

namespace MediaBrowser.Model.SyncPlay
{
    /// <summary>
    /// Class GroupStateUpdate.
    /// </summary>
    public class GroupStateUpdate
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="GroupStateUpdate"/> class.
        /// </summary>
        /// <param name="state">The state of the group.</param>
        /// <param name="reason">The reason of the state change.</param>
        /// <param name="waitingFor">The members the group is waiting for, when entering the Waiting state.</param>
        public GroupStateUpdate(GroupStateType state, PlaybackRequestType reason, IReadOnlyList<string>? waitingFor = null)
        {
            State = state;
            Reason = reason;
            WaitingFor = waitingFor ?? Array.Empty<string>();
        }

        /// <summary>
        /// Gets the state of the group.
        /// </summary>
        /// <value>The state of the group.</value>
        public GroupStateType State { get; }

        /// <summary>
        /// Gets the reason of the state change.
        /// </summary>
        /// <value>The reason of the state change.</value>
        public PlaybackRequestType Reason { get; }

        /// <summary>
        /// Gets the user@device labels of the members the group is currently
        /// waiting on. Only set when <see cref="State"/> is
        /// <see cref="GroupStateType.Waiting"/>.
        /// </summary>
        /// <value>The labels of the members holding up the group.</value>
        public IReadOnlyList<string> WaitingFor { get; }
    }
}
