using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace RunnerTray;

/// <summary>
/// One project in a CCTray feed: a repository and workflow.
/// </summary>
/// <param name="Name">For example "northwind-labs/storefront-web: CI".</param>
/// <param name="Activity">"Building" while a run is queued or running, else "Sleeping".</param>
/// <param name="LastBuildStatus">"Success", "Failure" or "Unknown" (cancelled, skipped, or no run finished yet).</param>
/// <param name="LastBuildLabel">The run number of the last finished run (the newest run when none finished).</param>
/// <param name="LastBuildTime">When that run finished.</param>
/// <param name="WebUrl">The newest run on GitHub.</param>
/// <param name="Workflow">The repository, workflow and branch the project stands for.</param>
public sealed record CcTrayProject(
    string Name, string Activity, string LastBuildStatus, string LastBuildLabel, DateTimeOffset LastBuildTime, string WebUrl, WorkflowStatus Workflow);

/// <summary>
/// Writes what RunnerTray sees as a CCTray feed (cctray.xml), the format CCMenu, Nevergreen, BuildNotify and
/// CCTray read, and as JSON for scripts (status.json). From the snapshot only; no GitHub requests.
/// </summary>
public static class CcTrayWriter
{
    /// <summary>The value of "format" in status.json.</summary>
    public const string JsonFormat = "runnertray-status";

    /// <summary>One project per repository and workflow, for the branch that stands for it (see <see cref="WorkflowStatus.Primary"/>).</summary>
    public static List<CcTrayProject> Projects(Snapshot snapshot) => TeamScreenView.Latest(snapshot.Runs)
        .Where(w => w.Primary)
        .Select(w => Project(snapshot.Owner, w))
        .ToList();

    public static CcTrayProject Project(string owner, WorkflowStatus w)
    {
        var finished = w.LastFinished;
        var shown = finished ?? w.Latest;
        var name = owner.Length > 0 ? $"{owner}/{w.Repo}: {w.Workflow}" : $"{w.Repo}: {w.Workflow}";
        var activity = w.Latest.State is RunState.Running or RunState.Queued ? "Building" : "Sleeping";
        var status = finished?.State switch
        {
            RunState.Success => "Success",
            RunState.Failure => "Failure",
            _ => "Unknown",
        };
        var label = (shown.Number > 0 ? shown.Number : shown.Id).ToString(CultureInfo.InvariantCulture);
        var time = finished is null ? shown.Created : shown.Updated;
        return new CcTrayProject(name, activity, status, label, time, w.Latest.Url, w);
    }

    /// <summary>An ISO 8601 time with its offset, for example 2026-11-28T14:05:09+01:00.</summary>
    public static string Time(DateTimeOffset at) => at.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    /// <summary>The cctray.xml document. Names and links are escaped by the XML writer.</summary>
    public static string Xml(IReadOnlyList<CcTrayProject> projects)
    {
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = true,
            NewLineChars = "\n",
            OmitXmlDeclaration = false,
            CheckCharacters = true,
        };
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, settings))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement("Projects");
            foreach (var p in projects)
            {
                writer.WriteStartElement("Project");
                writer.WriteAttributeString("name", Clean(p.Name));
                writer.WriteAttributeString("activity", p.Activity);
                writer.WriteAttributeString("lastBuildStatus", p.LastBuildStatus);
                writer.WriteAttributeString("lastBuildLabel", p.LastBuildLabel);
                writer.WriteAttributeString("lastBuildTime", Time(p.LastBuildTime));
                writer.WriteAttributeString("webUrl", Clean(p.WebUrl));
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
            writer.WriteEndDocument();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// status.json: the same projects with their repository, workflow and branch, the runner counts and the
    /// time of the data.
    /// </summary>
    public static string Json(Snapshot snapshot, IReadOnlyList<CcTrayProject> projects)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("format", JsonFormat);
            w.WriteNumber("version", 1);
            w.WriteString("owner", snapshot.Owner);
            w.WriteString("updated", Time(snapshot.DataAt ?? snapshot.At));
            w.WriteBoolean("stale", snapshot.Stale);
            w.WriteStartArray("projects");
            foreach (var p in projects)
            {
                w.WriteStartObject();
                w.WriteString("name", p.Name);
                w.WriteString("repo", p.Workflow.Repo);
                w.WriteString("workflow", p.Workflow.Workflow);
                w.WriteString("branch", p.Workflow.Branch);
                w.WriteString("state", TeamScreenView.Words(p.Workflow.Latest, System.Globalization.CultureInfo.InvariantCulture).ToLowerInvariant());
                w.WriteString("activity", p.Activity);
                w.WriteString("lastBuildStatus", p.LastBuildStatus);
                w.WriteString("lastBuildLabel", p.LastBuildLabel);
                w.WriteString("lastBuildTime", Time(p.LastBuildTime));
                w.WriteString("webUrl", p.WebUrl);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteStartObject("runners");
            w.WriteNumber("busy", snapshot.Runners.Count(r => r.Online && r.Busy));
            w.WriteNumber("idle", snapshot.Runners.Count(r => r.Online && !r.Busy));
            w.WriteNumber("offline", snapshot.Runners.Count(r => !r.Online));
            w.WriteEndObject();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Removes characters XML cannot hold (control characters other than tab and line ends, and half surrogate
    /// pairs). Emoji and other characters outside the Basic Multilingual Plane are kept.
    /// </summary>
    internal static string Clean(string text)
    {
        var clean = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], c))
            {
                clean.Append(c).Append(text[i + 1]);
                i++;
            }
            else if (XmlConvert.IsXmlChar(c))
            {
                clean.Append(c);
            }
        }

        return clean.Length == text.Length ? text : clean.ToString();
    }
}

/// <summary>An HTTP request as far as the feed needs it.</summary>
/// <param name="Method">For example "GET".</param>
/// <param name="Target">The path with its query, for example "/cctray.xml".</param>
/// <param name="Host">The Host header, or null when there is none.</param>
public sealed record FeedRequest(string Method, string Target, string? Host);

/// <summary>The answer to a feed request.</summary>
public sealed record FeedResponse(int Status, string Reason, string ContentType, string Body);

/// <summary>
/// The rules of the local feed: only GET, only /cctray.xml and /status.json, only with a Host header of 127.0.0.1 or
/// localhost (so a web page cannot read it through DNS rebinding). Pure, so it is tested without a network.
/// </summary>
public static class FeedRoutes
{
    public const string XmlPath = "/cctray.xml";

    public const string JsonPath = "/status.json";

    /// <summary>The longest request head read, in bytes. A feed request is a few hundred.</summary>
    public const int MaxHeadBytes = 8192;

    /// <summary>The address of the feed on this PC.</summary>
    public static string Url(int port, string path = XmlPath) => $"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}{path}";

    /// <summary>Reads the request line and the Host header. Null when it is not an HTTP/1.x request line.</summary>
    public static FeedRequest? Parse(string head)
    {
        var lines = head.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var parts = lines[0].Split(' ');
        if (parts.Length != 3 || parts[0].Length == 0 || !parts[0].All(char.IsAsciiLetterUpper)
            || parts[1].Length == 0 || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
        {
            return null;
        }

        string? host = null;
        foreach (var line in lines.Skip(1))
        {
            if (line.Length == 0) break;
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && line[..colon].Trim().Equals("Host", StringComparison.OrdinalIgnoreCase))
            {
                host = line[(colon + 1)..].Trim();
            }
        }

        return new FeedRequest(parts[0], parts[1], host);
    }

    /// <summary>The answer to a request. <paramref name="xml"/> and <paramref name="json"/> are only called for their path.</summary>
    public static FeedResponse Handle(FeedRequest? request, int port, Func<string> xml, Func<string> json)
    {
        if (request is null)
        {
            return Text(400, "Bad Request");
        }

        if (request.Method != "GET")
        {
            return Text(405, "Method Not Allowed");
        }

        if (request.Host is not { } host || !AllowedHost(host, port))
        {
            return Text(403, "Forbidden");
        }

        var path = request.Target.Split('?', '#')[0];
        return path switch
        {
            XmlPath => new FeedResponse(200, "OK", "application/xml; charset=utf-8", xml()),
            JsonPath => new FeedResponse(200, "OK", "application/json; charset=utf-8", json()),
            _ => Text(404, "Not Found"),
        };
    }

    /// <summary>The bytes sent for a response: status line, headers and body. The connection closes after it.</summary>
    public static byte[] Encode(FeedResponse response)
    {
        var body = Encoding.UTF8.GetBytes(response.Body);
        var head = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {response.Status} {response.Reason}\r\n")
            .Append(CultureInfo.InvariantCulture, $"Content-Type: {response.ContentType}\r\n")
            .Append(CultureInfo.InvariantCulture, $"Content-Length: {body.Length}\r\n")
            .Append("Cache-Control: no-store\r\n")
            .Append("X-Content-Type-Options: nosniff\r\n")
            .Append(response.Status == 405 ? "Allow: GET\r\n" : "")
            .Append("Connection: close\r\n\r\n")
            .ToString();
        return Encoding.ASCII.GetBytes(head).Concat(body).ToArray();
    }

    private static bool AllowedHost(string host, int port)
    {
        var p = port.ToString(CultureInfo.InvariantCulture);
        return host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) || host.Equals("127.0.0.1:" + p, StringComparison.OrdinalIgnoreCase)
            || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.Equals("localhost:" + p, StringComparison.OrdinalIgnoreCase);
    }

    private static FeedResponse Text(int status, string reason) => new(status, reason, "text/plain; charset=utf-8", reason + "\n");
}
