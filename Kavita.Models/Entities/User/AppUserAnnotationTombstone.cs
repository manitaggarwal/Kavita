using System;

namespace Kavita.Models.Entities.User;

/// <summary>
/// Records deleted annotations so companions can apply incremental delete operations.
/// </summary>
public class AppUserAnnotationTombstone
{
    public int Id { get; set; }
    /// <summary>
    /// The deleted annotation's primary key.
    /// </summary>
    public int AnnotationId { get; set; }
    public int AppUserId { get; set; }
    public DateTime DeletedUtc { get; set; }
}
