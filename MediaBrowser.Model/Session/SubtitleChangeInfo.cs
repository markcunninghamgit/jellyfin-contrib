using System;

namespace MediaBrowser.Model.Session
{
    /// <summary>
    /// Class SubtitleChangeInfo.
    /// </summary>
    public class SubtitleChangeInfo
    {
        /// <summary>
        /// Gets or sets the item id whose subtitles changed.
        /// </summary>
        /// <value>The item id.</value>
        public Guid ItemId { get; set; }
    }
}
