using System.Text;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace NexusClean.Infrastructure.Reporting;

public sealed class ReportExportService : IReportExportService
{
    public ReportExportService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public Task ExportHistoryCsvAsync(string filePath, IEnumerable<ActivityHistoryEntry> entries, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            var sb = new StringBuilder();
            sb.AppendLine("Timestamp (UTC),Operation,Title,Items Affected,Items Skipped,Errors,Bytes Reclaimed,Formatted Size,Succeeded,Summary");
            foreach (var e in entries)
            {
                sb.AppendLine(string.Join(",",
                    Csv(e.OccurredAt.ToString("O")),
                    Csv(e.OperationType.ToString()),
                    Csv(e.Title),
                    e.ItemsAffected,
                    e.ItemsSkipped,
                    e.ErrorCount,
                    e.BytesReclaimed,
                    Csv(ByteFormatter.Format(e.BytesReclaimed)),
                    e.Succeeded,
                    Csv(e.Summary)));
            }
            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }, ct);
    }

    public Task ExportHistoryPdfAsync(string filePath, IEnumerable<ActivityHistoryEntry> entries, string reportTitle, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var list = entries.ToList();
            var totalReclaimed = list.Sum(x => x.BytesReclaimed);
            var totalItems = list.Sum(x => x.ItemsAffected);
            var totalErrors = list.Sum(x => x.ErrorCount);
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);

            Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(32);
                    page.PageColor(Colors.White);
                    page.DefaultTextStyle(x => x.FontSize(9).FontColor("#1E293B"));

                    page.Header().Column(col =>
                    {
                        col.Item().Background("#0B111B").Padding(16).Row(row =>
                        {
                            row.RelativeItem().Column(c =>
                            {
                                c.Item().Text("NEXUS CLEAN").FontSize(20).Bold().FontColor("#36CFFF");
                                c.Item().Text(reportTitle).FontSize(11).FontColor("#F1F5FA");
                            });
                            row.ConstantItem(170).AlignRight().Column(c =>
                            {
                                c.Item().Text($"Generated: {DateTimeOffset.Now:yyyy-MM-dd HH:mm}").FontSize(8).FontColor("#94A6C2");
                                c.Item().Text($"Host: {Environment.MachineName}").FontSize(8).FontColor("#94A6C2");
                                c.Item().Text("Version 1.0.0").FontSize(8).FontColor("#766BFF");
                            });
                        });

                        col.Item().PaddingTop(12).Row(row =>
                        {
                            row.Spacing(10);
                            row.RelativeItem().Background("#F1F5F9").Border(1).BorderColor("#CBD5E1").Padding(8).Column(c =>
                            {
                                c.Item().Text("TOTAL ENTRIES").FontSize(7).Bold().FontColor("#64748B");
                                c.Item().Text(list.Count.ToString()).FontSize(16).Bold().FontColor("#0F172A");
                            });
                            row.RelativeItem().Background("#F1F5F9").Border(1).BorderColor("#CBD5E1").Padding(8).Column(c =>
                            {
                                c.Item().Text("ITEMS AFFECTED").FontSize(7).Bold().FontColor("#64748B");
                                c.Item().Text(totalItems.ToString("N0")).FontSize(16).Bold().FontColor("#0284C7");
                            });
                            row.RelativeItem().Background("#F1F5F9").Border(1).BorderColor("#CBD5E1").Padding(8).Column(c =>
                            {
                                c.Item().Text("SPACE RECLAIMED").FontSize(7).Bold().FontColor("#64748B");
                                c.Item().Text(ByteFormatter.Format(totalReclaimed)).FontSize(16).Bold().FontColor("#059669");
                            });
                            row.RelativeItem().Background("#F1F5F9").Border(1).BorderColor("#CBD5E1").Padding(8).Column(c =>
                            {
                                c.Item().Text("ERRORS").FontSize(7).Bold().FontColor("#64748B");
                                c.Item().Text(totalErrors.ToString("N0")).FontSize(16).Bold().FontColor(totalErrors > 0 ? "#E11D48" : "#0F172A");
                            });
                        });
                    });

                    page.Content().PaddingTop(14).Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(86);
                            cols.ConstantColumn(78);
                            cols.RelativeColumn(1.6f);
                            cols.ConstantColumn(52);
                            cols.ConstantColumn(68);
                            cols.RelativeColumn(1.8f);
                        });

                        table.Header(h =>
                        {
                            foreach (var hdr in new[] { "Date", "Operation", "Title", "Items", "Reclaimed", "Summary" })
                                h.Cell().Background("#111C2B").Padding(5).Text(hdr).FontSize(8).Bold().FontColor("#F1F5FA");
                        });

                        var alt = false;
                        foreach (var e in list)
                        {
                            var bg = alt ? "#F8FAFC" : "#FFFFFF";
                            alt = !alt;
                            table.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(4).Text(e.OccurredAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm")).FontSize(7.5f);
                            table.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(4).Text(e.OperationType.ToString()).FontSize(7.5f);
                            table.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(4).Text(e.Title).FontSize(7.5f).Bold();
                            table.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(4).AlignRight().Text(e.ItemsAffected.ToString()).FontSize(7.5f);
                            table.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(4).AlignRight().Text(ByteFormatter.Format(e.BytesReclaimed)).FontSize(7.5f);
                            table.Cell().Background(bg).BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(4).Text(e.Summary).FontSize(7.5f);
                        }
                    });

                    page.Footer().AlignCenter().Text(t =>
                    {
                        t.Span("NEXUS CLEAN — Advanced Windows Care System | Developed by Eng. Dhiaa Abdulrahman Al-Hmiri | Page ").FontSize(7.5f).FontColor("#64748B");
                        t.CurrentPageNumber().FontSize(7.5f).Bold();
                        t.Span(" / ").FontSize(7.5f);
                        t.TotalPages().FontSize(7.5f).Bold();
                    });
                });
            }).GeneratePdf(filePath);
        }, ct);
    }

    public Task ExportDiskAnalysisCsvAsync(string filePath, DiskAnalysisResult analysis, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            var sb = new StringBuilder();
            sb.AppendLine("Type,Name,Path,Size Bytes,Formatted Size,Files");
            foreach (var f in analysis.LargestFolders)
                sb.AppendLine(string.Join(",", "Folder", Csv(f.Name), Csv(f.FullPath), f.SizeBytes, Csv(ByteFormatter.Format(f.SizeBytes)), f.FileCount));
            foreach (var file in analysis.LargestFiles)
                sb.AppendLine(string.Join(",", "File", Csv(file.Name), Csv(file.FullPath), file.SizeBytes, Csv(ByteFormatter.Format(file.SizeBytes)), 1));
            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }, ct);
    }

    public Task ExportDiskAnalysisPdfAsync(string filePath, DiskAnalysisResult analysis, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(32);
                    page.Header().Background("#0B111B").Padding(14).Column(c =>
                    {
                        c.Item().Text("NEXUS CLEAN — Disk Analysis Report").FontSize(17).Bold().FontColor("#36CFFF");
                        c.Item().Text($"Root: {analysis.RootPath} | Total: {ByteFormatter.Format(analysis.TotalAnalyzedBytes)} | Files: {analysis.TotalFiles:N0}").FontSize(9).FontColor("#F1F5FA");
                    });
                    page.Content().PaddingTop(14).Column(col =>
                    {
                        col.Item().Text("Largest Folders").FontSize(11).Bold().FontColor("#0F172A");
                        col.Item().PaddingTop(4).Table(t =>
                        {
                            t.ColumnsDefinition(cs => { cs.RelativeColumn(2.5f); cs.ConstantColumn(80); cs.ConstantColumn(60); });
                            t.Header(h =>
                            {
                                h.Cell().Background("#111C2B").Padding(4).Text("Path").FontSize(8).Bold().FontColor("#FFFFFF");
                                h.Cell().Background("#111C2B").Padding(4).AlignRight().Text("Size").FontSize(8).Bold().FontColor("#FFFFFF");
                                h.Cell().Background("#111C2B").Padding(4).AlignRight().Text("Files").FontSize(8).Bold().FontColor("#FFFFFF");
                            });
                            foreach (var folder in analysis.LargestFolders.Take(25))
                            {
                                t.Cell().BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(3).Text(folder.FullPath).FontSize(7.5f);
                                t.Cell().BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(3).AlignRight().Text(ByteFormatter.Format(folder.SizeBytes)).FontSize(7.5f);
                                t.Cell().BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(3).AlignRight().Text(folder.FileCount.ToString("N0")).FontSize(7.5f);
                            }
                        });

                        col.Item().PaddingTop(12).Text("Largest Files").FontSize(11).Bold().FontColor("#0F172A");
                        col.Item().PaddingTop(4).Table(t =>
                        {
                            t.ColumnsDefinition(cs => { cs.RelativeColumn(3f); cs.ConstantColumn(80); });
                            t.Header(h =>
                            {
                                h.Cell().Background("#111C2B").Padding(4).Text("Path").FontSize(8).Bold().FontColor("#FFFFFF");
                                h.Cell().Background("#111C2B").Padding(4).AlignRight().Text("Size").FontSize(8).Bold().FontColor("#FFFFFF");
                            });
                            foreach (var file in analysis.LargestFiles.Take(25))
                            {
                                t.Cell().BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(3).Text(file.FullPath).FontSize(7.5f);
                                t.Cell().BorderBottom(0.5f).BorderColor("#E2E8F0").Padding(3).AlignRight().Text(ByteFormatter.Format(file.SizeBytes)).FontSize(7.5f);
                            }
                        });
                    });
                });
            }).GeneratePdf(filePath);
        }, ct);
    }

    private static string Csv(string value)
    {
        if (string.IsNullOrEmpty(value)) return "\"\"";
        var escaped = value.Replace("\"", "\"\"");
        return $"\"{escaped}\"";
    }
}
