using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.DTOs.Annotations;
using Kavita.Models.DTOs.Reader;

namespace Kavita.API.Services;

public interface IAnnotationService
{
    Task<AnnotationDto> CreateAnnotation(int userId, AnnotationDto dto, CancellationToken ct = default);
    Task<AnnotationDto> UpdateAnnotation(int userId, AnnotationDto dto, CancellationToken ct = default);

    /// <summary>
    /// Export all annotations for a user, or optionally specify which annotation exactly
    /// </summary>
    /// <param name="userId"></param>
    /// <param name="annotationIds"></param>
    /// <param name="ct"></param>
    /// <returns></returns>
    Task<string> ExportAnnotations(int userId, IList<int>? annotationIds = null, CancellationToken ct = default);

    /// <summary>
    /// Private companion sync: own annotations only, flat paginated upsert/delete stream.
    /// </summary>
    Task<HighlightsSyncResponseDto> GetHighlightsSync(int userId, string? cursor, int limit, bool fullSnapshot,
        CancellationToken ct = default);
}
