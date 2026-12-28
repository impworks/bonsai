using System;

namespace Bonsai.Areas.Admin.ViewModels.Pages;

/// <summary>
/// Collection of arguments for a fact value lookup in the page editor.
/// </summary>
public class FactSuggestQueryVM
{
    /// <summary>
    /// Beginning of the value typed by the user.
    /// </summary>
    public string Query { get; set; }

    /// <summary>
    /// Full key of the fact (e.g. "Bio.Eyes").
    /// </summary>
    public string FactKey { get; set; }

    /// <summary>
    /// ID of the page being edited (its own values are not suggested).
    /// </summary>
    public Guid? PageId { get; set; }
}
