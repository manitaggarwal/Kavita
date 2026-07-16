using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
using Kavita.API.Database;
using Kavita.API.Repositories;
using Kavita.API.Services;
using Kavita.API.Services.SignalR;
using Kavita.Common;
using Kavita.Models.DTOs.Annotations;
using Kavita.Models.DTOs.Reader;
using Kavita.Models.DTOs.SignalR;
using Kavita.Models.Entities.User;
using Kavita.Services.Helpers;
using Microsoft.Extensions.Logging;

namespace Kavita.Services;

public class AnnotationService(
    ILogger<AnnotationService> logger,
    IUnitOfWork unitOfWork,
    IBookService bookService,
    IEventHub eventHub)
    : IAnnotationService
{

    private static readonly JsonSerializerOptions ExportJsonSerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// Create a new Annotation for the user against a Chapter
    /// </summary>
    /// <param name="userId"></param>
    /// <param name="dto"></param>
    /// <param name="ct"></param>
    /// <returns></returns>
    /// <exception cref="KavitaException">Message is not localized</exception>
    public async Task<AnnotationDto> CreateAnnotation(int userId, AnnotationDto dto, CancellationToken ct = default)
    {
        try
        {
            if (dto.HighlightCount == 0 || string.IsNullOrWhiteSpace(dto.SelectedText))
            {
                throw new KavitaException("invalid-payload");
            }

            var chapter = await unitOfWork.ChapterRepository.GetChapterAsync(dto.ChapterId, ct: ct) ?? throw new KavitaException("chapter-doesnt-exist");
            var chapterTitle = string.Empty;

            try
            {
                var toc = await bookService.GenerateTableOfContents(chapter);
                var pageTocs = BookChapterItemHelper.GetTocForPage(toc, dto.PageNumber);
                if (pageTocs.Count > 0)
                {
                    chapterTitle = pageTocs[0].Title;
                }
            }
            catch (KavitaException)
            {
                /* Swallow */
            }

            var annotation = new AppUserAnnotation()
            {
                XPath = dto.XPath,
                EndingXPath = dto.EndingXPath,
                ChapterId = dto.ChapterId,
                SeriesId = dto.SeriesId,
                VolumeId = dto.VolumeId,
                LibraryId = dto.LibraryId,
                HighlightCount = dto.HighlightCount,
                SelectedText = dto.SelectedText,
                Comment = dto.Comment,
                CommentHtml = dto.CommentHtml,
                CommentPlainText = StripHtml(dto.CommentHtml),
                ContainsSpoiler = dto.ContainsSpoiler,
                PageNumber = dto.PageNumber,
                SelectedSlotIndex = dto.SelectedSlotIndex,
                AppUserId = userId,
                Context = dto.Context,
                ChapterTitle = chapterTitle
            };

            unitOfWork.AnnotationRepository.Attach(annotation);
            await unitOfWork.CommitAsync(ct);

            return (await unitOfWork.AnnotationRepository.GetAnnotationDto(annotation.Id, ct))!;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "There was an exception when creating an annotation on {ChapterId} - Page {Page}", dto.ChapterId, dto.PageNumber);
            throw new KavitaException("annotation-failed-create");
        }
    }

    /// <summary>
    /// Update the modifiable fields (Spoiler, highlight slot, and comment) for an annotation
    /// </summary>
    /// <param name="userId"></param>
    /// <param name="dto"></param>
    /// <param name="ct"></param>
    /// <returns></returns>
    /// <exception cref="KavitaException">Message is not localized</exception>
    public async Task<AnnotationDto> UpdateAnnotation(int userId, AnnotationDto dto, CancellationToken ct = default)
    {
        try
        {
            var annotation = await unitOfWork.AnnotationRepository.GetAnnotation(dto.Id, ct);
            if (annotation == null || annotation.AppUserId != userId) throw new KavitaException("denied");

            annotation.ContainsSpoiler = dto.ContainsSpoiler;
            annotation.SelectedSlotIndex = dto.SelectedSlotIndex;
            annotation.Comment = dto.Comment;
            annotation.CommentHtml = dto.CommentHtml;
            annotation.CommentPlainText = StripHtml(dto.CommentHtml);

            unitOfWork.AnnotationRepository.Update(annotation);

            if (!unitOfWork.HasChanges() || await unitOfWork.CommitAsync(ct))
            {
                dto = (await unitOfWork.AnnotationRepository.GetAnnotationDto(annotation.Id, ct))!;

                await eventHub.SendMessageToAsync(MessageFactory.AnnotationUpdate,
                    MessageFactory.AnnotationUpdateEvent(dto), userId, ct);

                return dto;
            }
        } catch (Exception ex)
        {
            logger.LogError(ex, "There was an exception updating Annotation for Chapter {ChapterId} - Page {PageNumber}",  dto.ChapterId, dto.PageNumber);
        }

        throw new KavitaException("generic-error");
    }

    public async Task<string> ExportAnnotations(int userId, IList<int>? annotationIds = null,
        CancellationToken ct = default)
    {
        try
        {
            // Get all annotations for the user with related data
            IList<FullAnnotationDto> annotations;
            if (annotationIds == null)
            {
                annotations = await unitOfWork.AnnotationRepository.GetFullAnnotationsByUserIdAsync(userId, ct);
            }
            else
            {
                annotations = await unitOfWork.AnnotationRepository.GetFullAnnotations(userId, annotationIds, ct);
            }

            var userIds = annotations.Select(a => a.UserId)
                .Distinct()
                .ToList();

            // Get users with preferences for highlight colors
            var users = (await unitOfWork.UserRepository.GetAllUsersAsync(AppUserIncludes.UserPreferences, false, ct))
                .Where(u => userIds.Contains(u.Id))
                .ToDictionary(u => u.Id, u => u);

            // Get settings for hostname
            var settings = await unitOfWork.SettingsRepository.GetSettingsDtoAsync(ct);
            var hostname = !string.IsNullOrWhiteSpace(settings.HostName) ? settings.HostName : $"http://localhost:{Configuration.Port}";

            // Group annotations by series, then by volume
            var exportData = annotations
                .GroupBy(a => new { a.SeriesId, a.SeriesName, a.LibraryId, a.LibraryName })
                .Select(seriesGroup => new
                {
                    series = new
                    {
                        id = seriesGroup.Key.SeriesId,
                        title = seriesGroup.Key.SeriesName,
                        libraryName = seriesGroup.Key.LibraryName,
                        libraryId = seriesGroup.Key.LibraryId
                    },
                    volumes = seriesGroup
                        .GroupBy(a => new { a.VolumeId, a.VolumeName })
                        .Select(volumeGroup => new
                        {
                            id = volumeGroup.Key.VolumeId,
                            title = volumeGroup.Key.VolumeName,
                            annotations = volumeGroup.Select(annotation =>
                            {
                                var user = users[annotation.UserId];
                                var highlightSlot = user.UserPreferences.BookReaderHighlightSlots
                                    .FirstOrDefault(slot => slot.SlotNumber == annotation.SelectedSlotIndex);

                                var slotColor = highlightSlot != null
                                    ? $"#{highlightSlot.Color.R:X2}{highlightSlot.Color.G:X2}{highlightSlot.Color.B:X2}"
                                    : "#000000";

                                var deepLink = $"{hostname}/library/{annotation.LibraryId}/series/{annotation.SeriesId}/book/{annotation.ChapterId}?incognitoMode=true&annotationId={annotation.Id}";

                                var obsidianTitle = $"{seriesGroup.Key.SeriesName} - {volumeGroup.Key.VolumeName}";
                                if (!string.IsNullOrWhiteSpace(annotation.ChapterTitle))
                                {
                                    obsidianTitle += $" - {annotation.ChapterTitle}";
                                }

                                return new
                                {
                                    id = annotation.Id,
                                    selectedText = annotation.SelectedText,
                                    comment = annotation.CommentHtml,
                                    context = annotation.Context,
                                    chapterTitle = annotation.ChapterTitle,
                                    pageNumber = annotation.PageNumber,
                                    slotColor,
                                    containsSpoiler = annotation.ContainsSpoiler,
                                    deepLink,
                                    createdUtc = annotation.CreatedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                                    lastModifiedUtc = annotation.LastModifiedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                                    obsidianTags = new[] { "#kavita", $"#{seriesGroup.Key.SeriesName.ToLowerInvariant().Replace(" ", "-")}", "#highlights" },
                                    obsidianTitle,
                                    obsidianBacklinks = new[] { $"[[{seriesGroup.Key.SeriesName} Series]]", $"[[{volumeGroup.Key.VolumeName}]]" }
                                };
                            }).ToArray(),
                        }).ToArray(),
                }).ToArray();

            // Serialize to JSON
            var json = JsonSerializer.Serialize(exportData, ExportJsonSerializerOptions);

            logger.LogInformation("Successfully exported {AnnotationCount} annotations for user {UserId}", annotations.Count, userId);

            return json;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to export annotations for user {UserId}", userId);
            throw new KavitaException("annotation-export-failed");
        }
    }

    /// <summary>
    /// Private multi-user companion sync contract. Always scopes to AppUserId == userId.
    /// </summary>
    public async Task<HighlightsSyncResponseDto> GetHighlightsSync(int userId, string? cursor, int limit,
        bool fullSnapshot, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit <= 0 ? 100 : limit, 1, 500);
        var settings = await unitOfWork.SettingsRepository.GetSettingsDtoAsync(ct);
        var hostname = !string.IsNullOrWhiteSpace(settings.HostName)
            ? settings.HostName.TrimEnd('/')
            : $"http://localhost:{Configuration.Port}";

        var user = await unitOfWork.UserRepository.GetUserByIdAsync(userId, AppUserIncludes.UserPreferences, ct);
        var cursorState = HighlightsSyncCursor.Decode(cursor);

        // Default: full snapshot when no cursor or caller requests full.
        var useFull = fullSnapshot || cursorState == null || cursorState.Phase == HighlightsSyncCursor.Phases.Full;
        if (useFull)
        {
            return await BuildFullSnapshotPage(userId, user, hostname, cursorState, limit, ct);
        }

        if (cursorState!.Phase == HighlightsSyncCursor.Phases.Deletes)
        {
            return await BuildDeletesPage(userId, hostname, cursorState, limit, ct);
        }

        return await BuildIncrementalUpsertsPage(userId, user, hostname, cursorState, limit, ct);
    }

    private async Task<HighlightsSyncResponseDto> BuildFullSnapshotPage(int userId, AppUser? user, string hostname,
        HighlightsSyncCursor? cursorState, int limit, CancellationToken ct)
    {
        var afterId = cursorState is { Phase: HighlightsSyncCursor.Phases.Full } ? cursorState.LastId : 0;
        var batch = await unitOfWork.AnnotationRepository.GetOwnAnnotationsForSyncAsync(userId, afterId, limit + 1, ct);
        var hasMore = batch.Count > limit;
        var page = hasMore ? batch.Take(limit).ToList() : batch.ToList();
        var changes = page.Select(a => ToUpsertChange(a, user, hostname)).ToList();

        string? nextCursor;
        if (hasMore)
        {
            nextCursor = HighlightsSyncCursor.Encode(new HighlightsSyncCursor
            {
                Phase = HighlightsSyncCursor.Phases.Full,
                LastId = page.Count == 0 ? afterId : page[^1].Id
            });
        }
        else
        {
            // Hand off to incremental watermark after a successful full pass.
            var watermark = page.Count == 0
                ? DateTime.UtcNow
                : page.Max(a => a.LastModifiedUtc);
            nextCursor = HighlightsSyncCursor.Encode(new HighlightsSyncCursor
            {
                Phase = HighlightsSyncCursor.Phases.Upserts,
                SinceUtc = watermark,
                LastId = 0,
                LastTombstoneId = 0
            });
        }

        return new HighlightsSyncResponseDto
        {
            SchemaVersion = 1,
            Mode = "full",
            HasMore = hasMore,
            NextCursor = nextCursor,
            Changes = changes
        };
    }

    private async Task<HighlightsSyncResponseDto> BuildIncrementalUpsertsPage(int userId, AppUser? user, string hostname,
        HighlightsSyncCursor cursorState, int limit, CancellationToken ct)
    {
        var since = cursorState.SinceUtc ?? DateTime.MinValue;
        var batch = await unitOfWork.AnnotationRepository.GetOwnAnnotationsModifiedSinceAsync(
            userId, since, cursorState.LastId, limit + 1, ct);
        var hasMore = batch.Count > limit;
        var page = hasMore ? batch.Take(limit).ToList() : batch.ToList();
        var changes = page.Select(a => ToUpsertChange(a, user, hostname)).ToList();

        string nextCursor;
        if (hasMore)
        {
            var last = page[^1];
            nextCursor = HighlightsSyncCursor.Encode(new HighlightsSyncCursor
            {
                Phase = HighlightsSyncCursor.Phases.Upserts,
                SinceUtc = last.LastModifiedUtc,
                LastId = last.Id,
                LastTombstoneId = cursorState.LastTombstoneId
            });
        }
        else
        {
            nextCursor = HighlightsSyncCursor.Encode(new HighlightsSyncCursor
            {
                Phase = HighlightsSyncCursor.Phases.Deletes,
                SinceUtc = since,
                LastId = 0,
                LastTombstoneId = 0
            });
            // Immediately include first delete page when room remains? Keep simple: next client call streams deletes.
        }

        return new HighlightsSyncResponseDto
        {
            SchemaVersion = 1,
            Mode = "incremental",
            // When upserts finish, client continues into the deletes phase via nextCursor.
            HasMore = true,
            NextCursor = nextCursor,
            Changes = changes
        };
    }

    private async Task<HighlightsSyncResponseDto> BuildDeletesPage(int userId, string hostname,
        HighlightsSyncCursor cursorState, int limit, CancellationToken ct)
    {
        var since = cursorState.SinceUtc ?? DateTime.MinValue;
        var batch = await unitOfWork.AnnotationRepository.GetOwnTombstonesSinceAsync(
            userId, since, cursorState.LastTombstoneId, limit + 1, ct);
        var hasMore = batch.Count > limit;
        var page = hasMore ? batch.Take(limit).ToList() : batch.ToList();
        var changes = page.Select(t => new HighlightsSyncChangeDto
        {
            Operation = "delete",
            AnnotationId = t.AnnotationId,
            DeletedUtc = t.DeletedUtc
        }).ToList();

        string? nextCursor;
        if (hasMore)
        {
            var last = page[^1];
            nextCursor = HighlightsSyncCursor.Encode(new HighlightsSyncCursor
            {
                Phase = HighlightsSyncCursor.Phases.Deletes,
                SinceUtc = last.DeletedUtc,
                LastTombstoneId = last.Id
            });
        }
        else
        {
            // Stable resume point for next incremental run (re-enter upserts phase with original since).
            nextCursor = HighlightsSyncCursor.Encode(new HighlightsSyncCursor
            {
                Phase = HighlightsSyncCursor.Phases.Upserts,
                SinceUtc = DateTime.UtcNow,
                LastId = 0,
                LastTombstoneId = 0
            });
        }

        return new HighlightsSyncResponseDto
        {
            SchemaVersion = 1,
            Mode = "incremental",
            HasMore = hasMore,
            NextCursor = nextCursor,
            Changes = changes
        };
    }

    private static HighlightsSyncChangeDto ToUpsertChange(AppUserAnnotation annotation, AppUser? user, string hostname)
    {
        var color = "#000000";
        if (user?.UserPreferences?.BookReaderHighlightSlots != null)
        {
            var slot = user.UserPreferences.BookReaderHighlightSlots
                .FirstOrDefault(s => s.SlotNumber == annotation.SelectedSlotIndex);
            if (slot != null)
            {
                color = $"#{slot.Color.R:X2}{slot.Color.G:X2}{slot.Color.B:X2}";
            }
        }

        var bookTitle = annotation.Chapter?.Volume?.Name ?? string.Empty;
        var seriesTitle = annotation.Series?.Name ?? string.Empty;
        var sourceUrl =
            $"{hostname}/library/{annotation.LibraryId}/series/{annotation.SeriesId}/book/{annotation.ChapterId}?annotation={annotation.Id}";

        return new HighlightsSyncChangeDto
        {
            Operation = "upsert",
            Annotation = new HighlightsSyncAnnotationDto
            {
                Id = annotation.Id,
                LibraryId = annotation.LibraryId,
                SeriesId = annotation.SeriesId,
                VolumeId = annotation.VolumeId,
                ChapterId = annotation.ChapterId,
                SeriesTitle = seriesTitle,
                BookTitle = bookTitle,
                ChapterTitle = annotation.ChapterTitle,
                SelectedText = annotation.SelectedText ?? string.Empty,
                Context = annotation.Context,
                CommentHtml = annotation.CommentHtml,
                HighlightColor = color,
                PageNumber = annotation.PageNumber,
                CreatedUtc = annotation.CreatedUtc,
                LastModifiedUtc = annotation.LastModifiedUtc,
                SourceUrl = sourceUrl
            }
        };
    }

    private string StripHtml(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        try
        {
            var document = new HtmlDocument();
            document.LoadHtml(html);

            return document.DocumentNode.InnerText.Replace("&nbsp;", " ");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Invalid html, cannot parse plain text");
            return string.Empty;
        }
    }

    /// <summary>
    /// Opaque cursor for highlights-sync pagination.
    /// </summary>
    private sealed class HighlightsSyncCursor
    {
        public static class Phases
        {
            public const string Full = "full";
            public const string Upserts = "upserts";
            public const string Deletes = "deletes";
        }

        public string Phase { get; set; } = Phases.Full;
        public int LastId { get; set; }
        public int LastTombstoneId { get; set; }
        public DateTime? SinceUtc { get; set; }

        public static string Encode(HighlightsSyncCursor cursor)
        {
            var json = JsonSerializer.Serialize(cursor);
            return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json));
        }

        public static HighlightsSyncCursor? Decode(string? cursor)
        {
            if (string.IsNullOrWhiteSpace(cursor)) return null;
            try
            {
                var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
                return JsonSerializer.Deserialize<HighlightsSyncCursor>(json);
            }
            catch
            {
                return null;
            }
        }
    }
}
