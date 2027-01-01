using System.Text.RegularExpressions;

namespace DotnetUpgradeReporter;

/// <summary>The rules an analysis uses. Tests can supply their own.</summary>
public sealed record RuleSet
{
    public IReadOnlyList<Rules.PackageRule> Packages { get; init; } = [];
    public IReadOnlyList<Rules.ReferenceRule> References { get; init; } = [];
    public IReadOnlyList<Rules.SourceRule> Source { get; init; } = [];
    public IReadOnlyList<Rules.FileRule> Files { get; init; } = [];
}

/// <summary>Known upgrade problems. Rules marked FrameworkOnly apply only to projects targeting .NET Framework.</summary>
public static class Rules
{
    /// <param name="Name">Package id. A trailing * matches any id with that prefix.</param>
    /// <param name="FixedIn">Versions at or above this one are fine. Null means every version is flagged.</param>
    public sealed record PackageRule(
        string Name, Severity Severity, string Title, string Advice, bool FrameworkOnly = false, Version? FixedIn = null)
    {
        public bool Matches(PackageRef package)
        {
            var nameMatches = Name.EndsWith('*')
                ? package.Name.StartsWith(Name[..^1], StringComparison.OrdinalIgnoreCase)
                : package.Name.Equals(Name, StringComparison.OrdinalIgnoreCase);

            if (!nameMatches || FixedIn is null) return nameMatches;
            // Without a readable version we can't claim the package is old.
            return Version.TryParse(package.Version?.Split('-', '+')[0], out var version) && version < FixedIn;
        }
    }

    public sealed record ReferenceRule(string Prefix, Severity Severity, string Title, string Advice);

    public sealed record SourceRule(Regex Pattern, Severity Severity, string Title, string Advice, bool FrameworkOnly);

    /// <summary>File types that show a .NET Framework technology is in use.</summary>
    public sealed record FileRule(string[] Extensions, Severity Severity, string Title, string Advice);

    public static RuleSet Default { get; } = new()
    {
        Packages = PackageRules(),
        References = ReferenceRules(),
        Source = SourceRules(),
        Files = FileRules(),
    };

    private static PackageRule[] PackageRules() =>
    [
        new("Microsoft.AspNet.Mvc", Severity.Blocker, "ASP.NET MVC 5 or earlier",
            "Port controllers, views and startup code to ASP.NET Core MVC.", true),
        // Listed before the Web API 2 rule because the first match wins.
        new("Microsoft.AspNet.WebApi.Client", Severity.Info, "Web API client library",
            "This package runs on modern .NET. New code can use System.Net.Http.Json instead.", true),
        new("Microsoft.AspNet.WebApi*", Severity.Blocker, "ASP.NET Web API 2",
            "Port controllers and routing to ASP.NET Core.", true),
        new("Microsoft.Owin*", Severity.Blocker, "OWIN/Katana pipeline",
            "Replace it with ASP.NET Core middleware.", true),
        new("Microsoft.AspNet.SignalR*", Severity.Blocker, "ASP.NET SignalR",
            "Move to ASP.NET Core SignalR. Clients must be updated at the same time.", true),
        new("Microsoft.AspNet.Identity*", Severity.Warning, "ASP.NET Identity 2",
            "Move to ASP.NET Core Identity and plan a user database migration.", true),
        new("Microsoft.AspNet.Web.Optimization*", Severity.Warning, "ASP.NET bundling and minification",
            "This isn't available in ASP.NET Core. Use a front-end build tool or a bundling package for ASP.NET Core.", true),
        new("CrystalReports*", Severity.Blocker, "Crystal Reports",
            "The runtime needs .NET Framework. Choose another reporting tool or isolate it in a separate service."),
        new("EntityFramework", Severity.Warning, "Entity Framework older than 6.3",
            "Upgrade to a current 6.x release, which runs on modern .NET. A move to EF Core can come later.",
            FixedIn: new(6, 3)),
        new("Newtonsoft.Json", Severity.Warning, "Newtonsoft.Json has a known vulnerability",
            "Upgrade to 13.0.1 or later (CVE-2024-21907).", FixedIn: new(13, 0, 1)),
        new("System.Data.SqlClient", Severity.Warning, "System.Data.SqlClient is deprecated",
            "Move to Microsoft.Data.SqlClient. Check connection strings, because encryption is on by default."),
        new("WindowsAzure.Storage", Severity.Warning, "WindowsAzure.Storage is deprecated",
            "Move to the Azure.Storage packages."),
        new("Microsoft.Azure.ServiceBus", Severity.Warning, "Microsoft.Azure.ServiceBus is deprecated",
            "Move to Azure.Messaging.ServiceBus."),
        new("WindowsAzure.ServiceBus", Severity.Warning, "WindowsAzure.ServiceBus is deprecated",
            "Move to Azure.Messaging.ServiceBus."),
        new("Microsoft.IdentityModel.Clients.ActiveDirectory", Severity.Warning, "Microsoft.IdentityModel.Clients.ActiveDirectory is deprecated",
            "Move this sign-in code (ADAL) to MSAL, in Microsoft.Identity.Client."),
    ];

    private static ReferenceRule[] ReferenceRules() =>
    [
        // Old project templates add System.Web, WCF, COM+ and Windows Forms references that often go unused,
        // so real use of those is detected in code instead.
        new("System.Web", Severity.Warning, "References System.Web",
            "Most of System.Web isn't in modern .NET. Remove the reference if it's unused. Otherwise, move that code to ASP.NET Core."),
        new("System.Workflow", Severity.Blocker, "Uses Windows Workflow Foundation",
            "Workflow Foundation isn't part of modern .NET. Evaluate CoreWF or another workflow engine."),
        new("System.Activities", Severity.Blocker, "Uses Windows Workflow Foundation",
            "Workflow Foundation isn't part of modern .NET. Evaluate CoreWF or another workflow engine."),
    ];

    private static SourceRule[] SourceRules() =>
    [
        Code(@"\bBinaryFormatter\b", Severity.Blocker, "Uses BinaryFormatter",
            "It's insecure, and it throws an exception from .NET 9 onward. Move to a safe format such as JSON, and plan for existing stored data.", false),
        Code(@"\bAppDomain\.CreateDomain\b", Severity.Blocker, "Creates application domains",
            "Modern .NET has a single AppDomain. Use separate processes or AssemblyLoadContext.", false),
        Code(@"\bCompileAssemblyFrom(Source|Dom|File)\b", Severity.Warning, "Compiles code at run time",
            "CodeDOM compilers throw an exception on modern .NET. Use Roslyn (Microsoft.CodeAnalysis) instead.", false),
        Code(@"\bSystem\.Runtime\.Remoting\b(?!\.Messaging\b)", Severity.Blocker, "Uses .NET Remoting",
            "Remoting isn't available in modern .NET. Replace it with gRPC or HTTP APIs, or remove the using line if nothing needs it.", true),
        Code(@"\bSystem\.Runtime\.Remoting\.Messaging\b", Severity.Warning, "Uses the Remoting.Messaging namespace",
            "It isn't in modern .NET. Replace CallContext with AsyncLocal, or remove the using line if nothing needs it.", true),
        Code(@"\bSystem\.Windows\.Forms\.(MainMenu|ContextMenu|MenuItem|ToolBar|StatusBar|DataGrid)\b", Severity.Warning, "Uses removed Windows Forms controls",
            "Replace MainMenu, ContextMenu, ToolBar, StatusBar and DataGrid with MenuStrip, ContextMenuStrip, ToolStrip, StatusStrip and DataGridView.", true),
        Code(@"\bSystem\.EnterpriseServices\b|\bServicedComponent\b", Severity.Blocker, "Uses COM+ (Enterprise Services)",
            "COM+ isn't available in modern .NET. Redesign the affected transactions or services.", true),
        // Syndication (RSS and Atom) shares the WCF namespace but has its own package for modern .NET.
        Code(@"\bSystem\.ServiceModel\b(?!\.Syndication\b)", Severity.Warning, "Uses WCF",
            "WCF clients can use the System.ServiceModel packages. WCF services need CoreWCF, gRPC or HTTP APIs.", true),
        Code(@"\bSystem\.Windows\.Forms\b", Severity.Info, "Uses Windows Forms",
            "Windows Forms runs on modern .NET, on Windows only. Test custom and third-party controls.", true),
        Code(@"\bSystem\.Drawing\b", Severity.Info, "Uses System.Drawing",
            "Image and font features need the System.Drawing.Common package, which supports Windows only.", true),
        Code(@"\bSystem\.Web\.(?!Http\b)|\bHttpContext\.Current\b|\b(HttpContextBase|HttpApplication|HttpRuntime|IHttpModule|IHttpHandler)\b", Severity.Blocker, "Code uses System.Web",
            "Move this code to the ASP.NET Core equivalents.", true),
        Code(@"\bThread\.CurrentThread\.Abort\s*\(|\bThread\.ResetAbort\s*\(", Severity.Warning, "Aborts threads",
            "Thread.Abort throws an exception on modern .NET. Use cancellation tokens.", false),
        Code(@"\bConfigurationManager\.", Severity.Info, "Reads settings through ConfigurationManager",
            "This can keep working through the System.Configuration.ConfigurationManager package. New code should use appsettings.json.", true),
    ];

    private static FileRule[] FileRules() =>
    [
        new([".aspx", ".ascx", ".master"], Severity.Blocker, "ASP.NET Web Forms page",
            "Web Forms isn't available in modern .NET. Pages must be rebuilt, for example in Razor Pages, Blazor or React."),
        new([".xaml"], Severity.Info, "Uses WPF",
            "WPF runs on modern .NET, on Windows only. Test custom and third-party controls."),
        new([".asmx"], Severity.Blocker, "ASMX web service",
            "ASMX isn't available in modern .NET. Replace it with an HTTP API, or CoreWCF if clients need SOAP."),
        new([".svc"], Severity.Blocker, "WCF service",
            "Hosting WCF services needs CoreWCF, or a move to gRPC or HTTP APIs."),
    ];

    private static SourceRule Code(string pattern, Severity severity, string title, string advice, bool frameworkOnly) =>
        new(new Regex(pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant), severity, title, advice, frameworkOnly);
}
