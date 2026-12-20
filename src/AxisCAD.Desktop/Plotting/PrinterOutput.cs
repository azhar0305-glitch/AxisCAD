using System.Globalization;
using System.Printing;
using System.Windows.Documents;
using System.Windows.Xps;
using AxisCAD.Plotting;

namespace AxisCAD.Desktop.Plotting;

/// <summary>
/// Windows printer output (docs/DXF_AND_PRINTING.md "Printing"): print tickets that ask for the plan's exact paper,
/// orientation and 100 % scaling, a check of the driver's capabilities before anything is sent, and submission
/// through the XPS print path. Success means the job was queued; the printer, not AxisCAD, completes it.
/// </summary>
internal static class PrinterOutput
{
    /// <summary>Paper sizes may differ from the driver's by this much (drivers round to tenths of a millimetre).</summary>
    private const double MediaToleranceMm = 0.6;

    public static IReadOnlyList<string> PrinterNames(out string? defaultName)
    {
        defaultName = null;
        try
        {
            using var server = new LocalPrintServer();
            using (var d = LocalPrintServer.GetDefaultPrintQueue())
            {
                defaultName = d.FullName;
            }

            var names = new List<string>();
            foreach (var queue in server.GetPrintQueues([EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections]))
            {
                using (queue)
                {
                    names.Add(queue.FullName);
                }
            }

            return names;
        }
        catch (Exception ex) when (ex is PrintSystemException or PrintQueueException or InvalidOperationException)
        {
            AppLog.Write("printer-list-failed", ex);
            return [];
        }
    }

    /// <summary>Print ticket for the plan: its paper (portrait media size plus orientation), one copy, no scaling.</summary>
    public static PrintTicket TicketFor(PrintQueue queue, PlotPlan plan)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(plan);
        var ticket = (queue.UserPrintTicket ?? queue.DefaultPrintTicket ?? new PrintTicket()).Clone();
        var shortMm = Math.Min(plan.PageWidthMm, plan.PageHeightMm);
        var longMm = Math.Max(plan.PageWidthMm, plan.PageHeightMm);
        ticket.PageMediaSize = MediaSize(shortMm, longMm);
        ticket.PageOrientation = plan.PageWidthMm > plan.PageHeightMm ? PageOrientation.Landscape : PageOrientation.Portrait;
        ticket.PageScalingFactor = 100;
        ticket.CopyCount = 1;
        return ticket;
    }

    /// <summary>
    /// Problems that would make the printed sheet differ from the plan: wrong paper, a printer that cannot print as
    /// close to the edge as the margins ask, or a scaling factor other than 100 %.
    /// </summary>
    public static IReadOnlyList<string> Check(PrintQueue queue, PrintTicket ticket, PlotPlan plan)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(ticket);
        ArgumentNullException.ThrowIfNull(plan);
        var problems = new List<string>();
        var shortMm = Math.Min(plan.PageWidthMm, plan.PageHeightMm);
        var longMm = Math.Max(plan.PageWidthMm, plan.PageHeightMm);
        if (ticket.PageMediaSize is { Width: { } w, Height: { } h })
        {
            var a = Math.Min(w, h) / WpfPlotTarget.DipsPerMm;
            var b = Math.Max(w, h) / WpfPlotTarget.DipsPerMm;
            if (Math.Abs(a - shortMm) > MediaToleranceMm || Math.Abs(b - longMm) > MediaToleranceMm)
            {
                problems.Add(string.Create(CultureInfo.InvariantCulture,
                    $"The printer is set to {a:0.#} × {b:0.#} mm paper, but the plot page is {shortMm:0.#} × {longMm:0.#} mm. AxisCAD does not scale the plot, so it may be cropped or placed off centre."));
            }
        }

        var landscape = plan.PageWidthMm > plan.PageHeightMm;
        if (ticket.PageOrientation is { } o && (o is PageOrientation.Landscape or PageOrientation.ReverseLandscape) != landscape)
        {
            problems.Add($"The printer is set to {o.ToString().ToLowerInvariant()} orientation, but the plot page is {(landscape ? "landscape" : "portrait")}.");
        }

        if (ticket.PageScalingFactor is { } f && f != 100)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"The printer's scaling is {f} %; distances will not match the plot scale."));
        }

        try
        {
            var caps = queue.GetPrintCapabilities(ticket);
            if (caps.PageImageableArea is { } area)
            {
                // The imageable area is given for the page as oriented by the ticket, in 1/96 inch.
                var left = area.OriginWidth / WpfPlotTarget.DipsPerMm;
                var top = area.OriginHeight / WpfPlotTarget.DipsPerMm;
                var right = left + (area.ExtentWidth / WpfPlotTarget.DipsPerMm);
                var bottom = top + (area.ExtentHeight / WpfPlotTarget.DipsPerMm);
                var p = plan.Printable;
                var planTop = plan.PageHeightMm - p.MaxY;
                var planBottom = plan.PageHeightMm - p.MinY;
                if (p.MinX < left - MediaToleranceMm || planTop < top - MediaToleranceMm
                    || p.MaxX > right + MediaToleranceMm || planBottom > bottom + MediaToleranceMm)
                {
                    problems.Add(string.Create(CultureInfo.InvariantCulture,
                        $"This printer cannot print closer than about {Math.Max(Math.Max(left, top), 0):0.#} mm to the paper edge; the page setup's margins are smaller, so the outer part of the plot may be cut off."));
                }
            }
        }
        catch (Exception ex) when (ex is PrintQueueException or PrintSystemException or InvalidOperationException)
        {
            problems.Add("The printer driver did not report its printable area; check the margins on the printed sheet.");
            AppLog.Write("printer-capabilities-failed", ex);
        }

        return problems;
    }

    /// <summary>Starts sending the document; <paramref name="completed"/> reports queued, cancelled or failed.</summary>
    public static XpsDocumentWriter Submit(PrintQueue queue, PrintTicket ticket, FixedDocument document, Action<bool, Exception?> completed)
    {
        ArgumentNullException.ThrowIfNull(queue);
        var writer = PrintQueue.CreateXpsDocumentWriter(queue);
        writer.WritingCompleted += (_, e) => completed(e.Cancelled, e.Error);
        writer.WriteAsync(document, ticket);
        return writer;
    }

    private static PageMediaSize MediaSize(double shortMm, double longMm)
    {
        var w = shortMm * WpfPlotTarget.DipsPerMm;
        var h = longMm * WpfPlotTarget.DipsPerMm;
        var name = (Math.Round(shortMm, 1), Math.Round(longMm, 1)) switch
        {
            (841, 1189) => PageMediaSizeName.ISOA0,
            (594, 841) => PageMediaSizeName.ISOA1,
            (420, 594) => PageMediaSizeName.ISOA2,
            (297, 420) => PageMediaSizeName.ISOA3,
            (210, 297) => PageMediaSizeName.ISOA4,
            (215.9, 279.4) => PageMediaSizeName.NorthAmericaLetter,
            (215.9, 355.6) => PageMediaSizeName.NorthAmericaLegal,
            _ => (PageMediaSizeName?)null,
        };
        return name is { } n ? new PageMediaSize(n, w, h) : new PageMediaSize(w, h);
    }
}
