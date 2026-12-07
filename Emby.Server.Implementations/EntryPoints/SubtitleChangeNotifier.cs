using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Extensions;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.EntryPoints;

/// <summary>
/// A <see cref="IHostedService"/> responsible for notifying sessions when the
/// subtitles of an item change - a remote download completed, a subtitle was
/// uploaded, or a subtitle was deleted.
/// </summary>
public sealed class SubtitleChangeNotifier : IHostedService
{
    private readonly ISessionManager _sessionManager;
    private readonly ISubtitleManager _subtitleManager;
    private readonly ILogger<SubtitleChangeNotifier> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="SubtitleChangeNotifier"/> class.
    /// </summary>
    /// <param name="sessionManager">The <see cref="ISessionManager"/>.</param>
    /// <param name="subtitleManager">The <see cref="ISubtitleManager"/>.</param>
    /// <param name="logger">The <see cref="ILogger{SubtitleChangeNotifier}"/>.</param>
    public SubtitleChangeNotifier(
        ISessionManager sessionManager,
        ISubtitleManager subtitleManager,
        ILogger<SubtitleChangeNotifier> logger)
    {
        _sessionManager = sessionManager;
        _subtitleManager = subtitleManager;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _subtitleManager.SubtitlesChanged += OnSubtitlesChanged;

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _subtitleManager.SubtitlesChanged -= OnSubtitlesChanged;

        return Task.CompletedTask;
    }

    private async void OnSubtitlesChanged(object? sender, SubtitleChangedEventArgs e)
    {
        try
        {
            var item = e.Item;

            if (item is not null)
            {
                await SendChangeNotification(item.Id, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending SubtitleChanged message");
        }
    }

    private async Task SendChangeNotification(Guid itemId, CancellationToken cancellationToken)
    {
        var userIds = _sessionManager.Sessions
            .Select(i => i.UserId)
            .Where(i => !i.IsEmpty())
            .Distinct()
            .ToList();

        if (userIds.Count == 0)
        {
            return;
        }

        await _sessionManager.SendMessageToUserSessions(
            userIds,
            SessionMessageType.SubtitleChanged,
            new SubtitleChangeInfo
            {
                ItemId = itemId
            },
            cancellationToken).ConfigureAwait(false);
    }
}
