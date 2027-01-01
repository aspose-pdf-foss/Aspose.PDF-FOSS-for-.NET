using System.Globalization;
using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

internal sealed partial class TextStateModifier
{
    /// <summary>Consumes one content token: operands accumulate (arrays and dictionaries skipped whole), a Tf remembers the font name span and its encoding, a show operator whose decoded text holds the search text yields the swap site - exactly when the show is the text alone, else as the containing candidate.</summary>
    private static bool ScanTfNameToken(TfNameRangeState tn)
    {
        var startPos = (int)tn.lexer.Position;
        var token = tn.lexer.NextToken();
        if (token.Kind == TokenKind.Eof) return false;
        var endPos = (int)tn.lexer.Position;

        switch (token.Kind)
        {
            case TokenKind.Integer:
                tn.operands.Add((token.Kind, new PdfInteger(token.IntValue), startPos, endPos));
                break;
            case TokenKind.Real:
                tn.operands.Add((token.Kind, new PdfReal(token.RealValue), startPos, endPos));
                break;
            case TokenKind.LiteralString:
                tn.operands.Add((token.Kind, new PdfString(token.BytesValue!), startPos, endPos));
                break;
            case TokenKind.HexString:
                tn.operands.Add((token.Kind, new PdfString(token.BytesValue!, isHex: true), startPos, endPos));
                break;
            case TokenKind.Name:
                tn.operands.Add((token.Kind, new PdfName(token.StringValue!), startPos, endPos));
                break;
            case TokenKind.ArrayStart:
            {
                var arrTexts = new StringBuilder();
                while (true)
                {
                    var t = tn.lexer.NextToken();
                    if (t.Kind == TokenKind.Eof) return false;
                    if (t.Kind == TokenKind.ArrayEnd) break;
                    if (t.Kind == TokenKind.LiteralString || t.Kind == TokenKind.HexString)
                    {
                        var strBytes = t.BytesValue;
                        if (strBytes is not null)
                            arrTexts.Append(DecodeTextString(strBytes, tn.currentToUnicode, tn.currentCodes));
                    }
                }
                tn.arrayDecoded = arrTexts.ToString();
                tn.operands.Add((TokenKind.ArrayStart, new PdfString(
                    Cp1252.GetBytes(arrTexts.ToString())), startPos, (int)tn.lexer.Position));
                break;
            }
            case TokenKind.DictStart:
            {
                int depth = 1;
                while (depth > 0)
                {
                    var t = tn.lexer.NextToken();
                    if (t.Kind == TokenKind.Eof) return false;
                    if (t.Kind == TokenKind.DictStart) depth++;
                    if (t.Kind == TokenKind.DictEnd) depth--;
                }
                tn.operands.Clear();
                break;
            }
            case TokenKind.Keyword:
            {
                var op = token.StringValue!;
                switch (op)
                {
                    case "Tf":
                        if (!NoteTfOperator(tn)) return false;
                        break;
                    case "'":
                    case "\"":
                        NextTfScanLine(tn);
                        if (!MatchTfShowOperator(tn, op)) return false;
                        break;
                    case "Tj":
                    case "TJ":
                        if (!MatchTfShowOperator(tn, op)) return false;
                        break;
                    default:
                        TrackTfScanPosition(tn, op);
                        break;
                }
                tn.operands.Clear();
                break;
            }
            default:
                tn.operands.Clear();
                break;
        }
        return true;
    }

    /// <summary>A show operator: decodes its string with the current font's ToUnicode; when the text is inside and a Tf precedes it, records the swap site - the exact match ends the scan, a containing show is kept as the fallback. False to stop the scan.</summary>
    private static bool MatchTfShowOperator(TfNameRangeState tn, string op)
    {
        if (tn.operands.Count >= 1 && tn.operands[^1].obj is PdfString showStr)
        {
            var decoded = tn.operands[^1].kind == TokenKind.ArrayStart && tn.arrayDecoded is not null
                ? tn.arrayDecoded
                : DecodeTextString(showStr.Value, tn.currentToUnicode, tn.currentCodes);
            var alreadyDone = tn.alreadyReplacedRes is not null
                && string.Equals(tn.currentFontRes, tn.alreadyReplacedRes, StringComparison.Ordinal);
            if (decoded.Contains(tn.text) && tn.lastTfNameStart >= 0 && tn.currentFontResolved
                && !alreadyDone)
            {
                var litOk = op == "Tj" && tn.operands[^1].kind == TokenKind.LiteralString;
                var site = new FontSwapSite(tn.lastTfNameStart, tn.lastTfNameEnd,
                    litOk ? tn.operands[^1].startPos : -1,
                    litOk ? tn.operands[^1].endPos : -1,
                    tn.lastTfSize, decoded,
                    tn.operands[^1].startPos, tn.operands[^1].endPos,
                    Composite: !tn.currentFontIsSimple);
                if (tn.targetY is not { } targetY)
                {
                    if (decoded.Length == tn.text.Length) { tn.found = site; return false; }
                    tn.containing ??= site;
                    return true;
                }
                // Placed by its baseline: the nearest run of each kind wins, and a run on the
                // baseline itself ends the scan.
                var distance = Math.Abs(tn.ctmD * tn.tmTy + tn.ctmTy - targetY);
                if (decoded.Length == tn.text.Length)
                {
                    if (distance < tn.foundDistance) { tn.found = site; tn.foundDistance = distance; }
                    if (distance <= OnBaselinePt) return false;
                }
                else if (distance < tn.containingDistance) { tn.containing = site; tn.containingDistance = distance; }
            }
        }
        return true;
    }

    /// <summary>How close a show's baseline is to the fragment's to be taken as its own.</summary>
    private const double OnBaselinePt = 0.5;

    /// <summary>The text-positioning and graphics-state operators that move where a show lands:
    /// the line start (BT, Td, TD, Tm, T*, TL) and the vertical part of the CTM (q, Q, cm).</summary>
    private static void TrackTfScanPosition(TfNameRangeState tn, string op)
    {
        double N(int i) => tn.operands[i].obj switch { PdfInteger n => n.Value, PdfReal r => r.Value, _ => 0 };
        var count = tn.operands.Count;
        switch (op)
        {
            case "BT": tn.tmB = 0; tn.tmD = 1; tn.tmTy = tn.lineTy = 0; break;
            case "TL" when count >= 1: tn.leading = N(count - 1); break;
            case "Td" or "TD" when count >= 2:
                if (op == "TD") tn.leading = -N(count - 1);
                tn.lineTy = N(count - 2) * tn.tmB + N(count - 1) * tn.tmD + tn.lineTy;
                tn.tmTy = tn.lineTy;
                break;
            case "Tm" when count >= 6:
                tn.tmB = N(count - 5); tn.tmD = N(count - 3); tn.tmTy = tn.lineTy = N(count - 1);
                break;
            case "T*": NextTfScanLine(tn); break;
            case "q": tn.ctmStack.Push((tn.ctmD, tn.ctmTy)); break;
            case "Q" when tn.ctmStack.Count > 0: (tn.ctmD, tn.ctmTy) = tn.ctmStack.Pop(); break;
            case "cm" when count >= 6:
                // Vertical scale and offset only, as the colour modifier reads a baseline.
                tn.ctmTy = N(count - 1) * tn.ctmD + tn.ctmTy;
                tn.ctmD = N(count - 3) * tn.ctmD;
                break;
        }
    }

    /// <summary>T* and the quote operators: the next line, one leading down.</summary>
    private static void NextTfScanLine(TfNameRangeState tn)
    {
        tn.lineTy = -tn.leading * tn.tmD + tn.lineTy;
        tn.tmTy = tn.lineTy;
    }

    /// <summary>A Tf operator: remembers the font name's byte span and resolves its encoding for the shows that follow.</summary>
    private static bool NoteTfOperator(TfNameRangeState tn)
    {
        if (tn.operands.Count >= 2 && tn.operands[0].obj is PdfName fn)
        {
            tn.currentFontRes = fn.Value;
            if (tn.fonts.TryGetValue(fn.Value, out var fontDict))
            {
                tn.currentToUnicode = TextAbsorber.ParseToUnicodeFromDict(fontDict, tn.reader);
                tn.currentCodes = ShowCodespace.OfFont(fontDict, tn.reader);
                tn.currentFontIsSimple = fontDict.GetName("Subtype") != "Type0";
                tn.currentFontResolved = true;
            }
            else
            {
                tn.currentToUnicode = null;
                tn.currentCodes = null;
                tn.currentFontIsSimple = false;
                tn.currentFontResolved = false;
            }
            tn.lastTfNameStart = tn.operands[0].startPos;
            tn.lastTfNameEnd = tn.operands[0].endPos;
            if (tn.operands[1].obj is PdfInteger ti) tn.lastTfSize = ti.Value;
            else if (tn.operands[1].obj is PdfReal tr) tn.lastTfSize = tr.Value;
            else tn.lastTfSize = 0;
        }
        return true;
    }
}
