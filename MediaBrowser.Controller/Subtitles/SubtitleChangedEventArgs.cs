#nullable disable

using System;
using MediaBrowser.Controller.Entities;

namespace MediaBrowser.Controller.Subtitles
{
    /// <summary>
    /// An event that occurs when the subtitles of an item are added or removed.
    /// </summary>
    public class SubtitleChangedEventArgs : EventArgs
    {
        /// <summary>
        /// Gets or sets the item.
        /// </summary>
        public BaseItem Item { get; set; }
    }
}
