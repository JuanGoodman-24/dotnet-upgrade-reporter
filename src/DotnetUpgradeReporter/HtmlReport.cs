using System.Globalization;
using System.Net;
using System.Text;

namespace DotnetUpgradeReporter;

/// <summary>Writes a single HTML file with no scripts or external resources.</summary>
public static class HtmlReport
{
    public static string Render(ScanReport report)
    {
        var projects = report.Projects;
        var plan = UpgradePlanner.Plan(projects);
        var html = new StringBuilder();

        html.Append($"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Upgrade report: {E(report.Name)}</title>
            <style>{Css}</style>
            </head>
            <body><main>
            <h1>.NET upgrade report</h1>
            <p class="muted">{E(report.Name)} · {report.Date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}</p>
            <p class="lead">{E(report.Summary)}</p>
            <p class="muted">Ready to upgrade means the project still runs only on .NET Framework, but this scan found nothing in the way.</p>
            {string.Concat(report.Notes.Select(n => $"<p class=\"muted\">{E(n)}</p>"))}
            <div class="scroll"><table>
            <thead><tr><th>Project</th><th>Framework</th><th>Status</th><th>Blockers</th><th>Warnings</th></tr></thead>
            <tbody>

            """);

        for (var i = 0; i < projects.Count; i++)
        {
            var p = projects[i];
            html.AppendLine($"""<tr><td><a href="#p{i}">{E(p.Name)}</a></td><td>{E(Frameworks(p))}</td><td>{E(p.Status)}</td><td>{p.Blockers}</td><td>{p.Warnings}</td></tr>""");
        }
        html.AppendLine("</tbody></table></div>");
        AppendPlan(html, plan, projects);

        for (var i = 0; i < projects.Count; i++)
        {
            var p = projects[i];
            html.AppendLine($"""<section id="p{i}"><h2>{E(p.Name)}</h2><p class="muted">{E(p.Path)} · {E(Frameworks(p))} · {p.Packages.Count} direct package(s)</p>""");
            if (plan.FirstOrDefault(item => item.Project == p) is { } planned)
            {
                html.AppendLine($"<h3>Checklist</h3><ol>{string.Concat(planned.Checklist.Select(step => $"<li>{E(step)}</li>"))}</ol>");
                if (p.Findings.Count > 0) html.AppendLine("<h3>Findings</h3>");
            }
            if (p.Findings.Count == 0) html.AppendLine("<p>No known upgrade issues found.</p>");
            foreach (var f in p.Findings)
            {
                html.AppendLine($"""<article class="{f.Severity.ToString().ToLowerInvariant()}"><h3><span>{f.Severity}</span> {E(f.Title)}</h3><p>{E(f.Advice)}</p><code>{E(f.Location)}</code></article>""");
            }
            html.AppendLine("</section>");
        }

        html.Append("""
            <section><h2>What this report doesn't cover</h2>
            <p>This is a first look based on project files and simple code searches. It doesn't build or run the code, check packages' own dependencies, or look for every vulnerability. Confirm the findings with a developer before estimating cost.</p></section>
            </main></body></html>

            """);
        return html.ToString();
    }

    private static void AppendPlan(StringBuilder html, IReadOnlyList<PlanItem> plan, IReadOnlyList<ProjectReport> projects)
    {
        if (plan.Count == 0) return;

        html.AppendLine("""
            <section><h2>Suggested upgrade plan</h2>
            <p>Work through the stages in order. Projects in the same stage don't depend on each other, so they can be upgraded at the same time. Effort is a rough size based on the findings, not a time estimate.</p>
            """);
        foreach (var stage in plan.GroupBy(i => i.Stage))
        {
            html.AppendLine($"""<h3>Stage {stage.Key}</h3><div class="scroll"><table><thead><tr><th>Project</th><th>Effort</th><th>Why</th><th>Waits for</th></tr></thead><tbody>""");
            foreach (var item in stage)
            {
                var index = projects.TakeWhile(p => p != item.Project).Count();
                html.AppendLine($"""<tr><td><a href="#p{index}">{E(item.Project.Name)}</a></td><td>{item.Effort}</td><td>{E(item.Why)}</td><td>{E(Shorten(item.WaitsFor))}</td></tr>""");
            }
            html.AppendLine("</tbody></table></div>");
        }
        html.AppendLine("</section>");
    }

    private static string Shorten(IReadOnlyList<string> names) =>
        names.Count == 0 ? "–" : string.Join(", ", names.Take(3)) + (names.Count > 3 ? $" and {names.Count - 3} more" : "");

    private static string Frameworks(ProjectReport p) => p.Frameworks.Count == 0 ? "Unknown" : string.Join(", ", p.Frameworks);

    private static string E(string text) => WebUtility.HtmlEncode(text);

    private const string Css = """
        :root{color-scheme:light dark;--line:light-dark(#d5d9e0,#3a404b);--muted:light-dark(#59616e,#a5adba)}
        body{margin:0;font:16px/1.5 system-ui,sans-serif;background:light-dark(#fff,#16191f);color:light-dark(#1c2128,#e8ebf0)}
        main{max-width:860px;margin:auto;padding:40px 20px}
        h1{margin:0;font-size:2rem}h2{margin:40px 0 4px}h3{margin:0;font-size:1rem}
        .muted{color:var(--muted);margin:4px 0 16px;overflow-wrap:anywhere}.lead{font-size:1.2rem}
        .scroll{overflow-x:auto}table{border-collapse:collapse;width:100%}
        th,td{text-align:left;padding:8px 12px 8px 0;border-bottom:1px solid var(--line)}
        a{color:light-dark(#0b57c2,#8ab8ff)}
        article{border:1px solid var(--line);border-radius:8px;padding:12px 16px;margin:12px 0;break-inside:avoid}
        section>h3{margin:20px 0 6px}ol{margin:4px 0 16px;padding-left:24px}td{vertical-align:top}
        article p{margin:4px 0}article span{font-size:.8rem;padding:2px 8px;border-radius:4px;margin-right:6px}
        .blocker span{background:#b3261e;color:#fff}.warning span{background:#ffd479;color:#3b2900}
        .info span{background:light-dark(#dfe5ee,#3a4352)}
        code{font-size:.85rem;color:var(--muted);overflow-wrap:anywhere}
        """;
}
