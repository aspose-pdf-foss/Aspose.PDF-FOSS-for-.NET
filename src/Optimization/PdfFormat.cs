namespace Aspose.Pdf;

/// <summary>
/// PDF format/conformance level for validation and conversion. The members keep their established numbers, so a
/// format stored or cast as a number names the same format.
/// </summary>
public enum PdfFormat
{
    /// <summary>Standard PDF (no conformance).</summary>
    Pdf = 27,

    /// <summary>PDF/A-1a (ISO 19005-1, Level A).</summary>
    PDF_A_1A = 0,

    /// <summary>PDF/A-1b (ISO 19005-1, Level B).</summary>
    PDF_A_1B = 1,

    /// <summary>PDF/A-2a (ISO 19005-2, Level A).</summary>
    PDF_A_2A = 2,

    /// <summary>PDF/A-2b (ISO 19005-2, Level B).</summary>
    PDF_A_2B = 4,

    /// <summary>PDF/A-3a (ISO 19005-3, Level A).</summary>
    PDF_A_3A = 3,

    /// <summary>PDF/A-3b (ISO 19005-3, Level B).</summary>
    PDF_A_3B = 6,

    /// <summary>PDF/A-2u (ISO 19005-2, Level U — Unicode text).</summary>
    PDF_A_2U = 5,

    /// <summary>PDF/A-3u (ISO 19005-3, Level U — Unicode text).</summary>
    PDF_A_3U = 7,

    /// <summary>PDF/A-4 (ISO 19005-4).</summary>
    PDF_A_4 = 22,

    /// <summary>PDF/A-4e (ISO 19005-4, engineering documents).</summary>
    PDF_A_4E = 23,

    /// <summary>PDF/A-4f (ISO 19005-4, embedded files).</summary>
    PDF_A_4F = 24,

    /// <summary>ZUGFeRD (electronic invoicing, based on PDF/A-3).</summary>
    ZUGFeRD = 21,

    /// <summary>PDF/UA-1 (ISO 14289-1, universal accessibility).</summary>
    PDF_UA_1 = 17,

    /// <summary>PDF/X-1a (ISO 15930-1).</summary>
    PDF_X_1A = 19,

    /// <summary>PDF/X-3 (ISO 15930-3).</summary>
    PDF_X_3 = 20,

    /// <summary>PDF 1.0.</summary>
    v_1_0 = 8,

    /// <summary>PDF 1.1.</summary>
    v_1_1 = 9,

    /// <summary>PDF 1.2.</summary>
    v_1_2 = 10,

    /// <summary>PDF 1.3.</summary>
    v_1_3 = 11,

    /// <summary>PDF 1.4.</summary>
    v_1_4 = 12,

    /// <summary>PDF 1.5.</summary>
    v_1_5 = 13,

    /// <summary>PDF 1.6.</summary>
    v_1_6 = 14,

    /// <summary>PDF 1.7 (ISO 32000-1).</summary>
    v_1_7 = 15,

    /// <summary>PDF 2.0 (ISO 32000-2).</summary>
    v_2_0 = 16,

    /// <summary>PDF/E-1 (engineering, ISO 24517-1).</summary>
    PDF_E_1 = 26,

    /// <summary>PDF/X-1a:2001 (ISO 15930-1, 2001 edition).</summary>
    PDF_X_1A_2001 = 18,

    /// <summary>PDF/X-4 (ISO 15930-7).</summary>
    PDF_X_4 = 25,
}

/// <summary>
/// Action to take when transparency is encountered during PDF/A conversion.
/// </summary>
public enum ConvertTransparencyAction
{
    /// <summary>Default handling — remove transparency.</summary>
    Default,
    /// <summary>Mask transparent areas.</summary>
    Mask,
}

/// <summary>
/// Action to take when a conversion error is found.
/// </summary>
public enum ConvertErrorAction
{
    /// <summary>Delete problematic elements.</summary>
    Delete,

    /// <summary>Do nothing (log only).</summary>
    None,
}
