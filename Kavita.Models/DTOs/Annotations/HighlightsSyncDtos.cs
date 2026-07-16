using System;
using System.Collections.Generic;

namespace Kavita.Models.DTOs.Annotations;

/// <summary>
/// Versioned envelope for the private companion highlights sync contract.
/// </summary>
public sealed class HighlightsSyncResponseDto
{
    public int SchemaVersion { get; set; } = 1;
    public string? NextCursor { get; set; }
    public bool HasMore { get; set; }
    public string Mode { get; set; } = "full";
    public IList<HighlightsSyncChangeDto> Changes { get; set; } = [];
}

public sealed class HighlightsSyncChangeDto
{
    /// <summary>
    /// upsert | delete
    /// </summary>
    public required string Operation { get; set; }
    public HighlightsSyncAnnotationDto? Annotation { get; set; }
    public int? AnnotationId { get; set; }
    public DateTime? DeletedUtc { get; set; }
}

public sealed class HighlightsSyncAnnotationDto
{
    public int Id { get; set; }
    public int LibraryId { get; set; }
    public int SeriesId { get; set; }
    public int VolumeId { get; set; }
    public int ChapterId { get; set; }
    public string SeriesTitle { get; set; } = string.Empty;
    public string BookTitle { get; set; } = string.Empty;
    public string? ChapterTitle { get; set; }
    public string SelectedText { get; set; } = string.Empty;
    public string? Context { get; set; }
    public string? CommentHtml { get; set; }
    public string? HighlightColor { get; set; }
    public int PageNumber { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime LastModifiedUtc { get; set; }
    public string SourceUrl { get; set; } = string.Empty;
}
