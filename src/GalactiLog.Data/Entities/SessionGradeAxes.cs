using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace GalactiLog.Data.Entities;

/// <summary>One night's own selection of the axes its frames are scored by. A row exists only for
/// a night whose selection was set on that night; a night without one follows the default in
/// <c>display.target_page.grade_axes</c>.</summary>
[Table("session_grade_axes")]
public class SessionGradeAxes
{
    [Column("id")] public Guid Id { get; set; }
    [Column("target_id")] public Guid TargetId { get; set; }
    [Column("session_date")] public DateOnly SessionDate { get; set; }

    /// <summary>The selection in <c>GradeAxesText</c>'s stored form.</summary>
    [Column("axes")] public string Axes { get; set; } = "";
    [Column("updated_at")] public DateTime UpdatedAt { get; set; }
}
