using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

static class Updates
{
    public const string Version = "0.1.0-beta";
    const string Endpoint = "https://api.github.com/repos/magic-molmol/LeiTimeGuard/releases";
    const int MaximumBytes = 2 * 1024 * 1024;
    const int TimeoutMs = 10000;

    // Only retrieve the public release list. Never follow a URL supplied by the response.
    public static string Check()
    {
        var elapsed = Stopwatch.StartNew();
        var request = WebRequest.CreateHttp(Endpoint);
        request.Method = "GET";
        request.Accept = "application/vnd.github+json";
        request.UserAgent = "LeiTimeGuard/" + Version;
        request.AllowAutoRedirect = false;
        request.UseDefaultCredentials = false;
        request.Credentials = null;
        request.PreAuthenticate = false;
        request.AutomaticDecompression = DecompressionMethods.None;
        request.MaximumResponseHeadersLength = 64;
        request.Timeout = TimeoutMs;
        request.ReadWriteTimeout = 4000;
        try
        {
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if (response.StatusCode != HttpStatusCode.OK)
                    throw new WebException("Unexpected HTTP status " + (int)response.StatusCode);
                if (response.ContentLength > MaximumBytes)
                    throw new InvalidDataException("Release list exceeds the size limit.");
                using (var stream = response.GetResponseStream()) return Latest(ReadBounded(stream, elapsed));
            }
        }
        catch (WebException error)
        {
            if (error.Response != null)
                error.Response.Dispose();
            throw;
        }
    }

    static string ReadBounded(Stream stream, Stopwatch elapsed)
    {
        if (stream == null)
            throw new InvalidDataException("Empty release response.");
        using (var data = new MemoryStream())
        {
            var buffer = new byte[8192];
            for (;;)
            {
                int count = stream.Read(buffer, 0, buffer.Length);
                if (elapsed.ElapsedMilliseconds > TimeoutMs)
                    throw new TimeoutException("Release check timed out.");
                if (count == 0)
                    break;
                if (data.Length + count > MaximumBytes)
                    throw new InvalidDataException("Release list exceeds the size limit.");
                data.Write(buffer, 0, count);
            }
            return new UTF8Encoding(false, true).GetString(data.GetBuffer(), 0, (int)data.Length);
        }
    }

    // SemVer precedence, with an optional Git tag prefix. Build metadata does not change precedence.
    static readonly Regex TagPattern =
        new Regex(@"\A[vV]?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)" +
                      @"(?:-([0-9a-zA-Z-]+(?:\.[0-9a-zA-Z-]+)*))?(?:\+[0-9a-zA-Z-]+(?:\.[0-9a-zA-Z-]+)*)?\z",
                  RegexOptions.CultureInvariant);

    static bool Numeric(string part)
    {
        foreach (char c in part)
            if (c < '0' || c > '9')
                return false;
        return true;
    }

    static string[] Parse(string tag)
    {
        if (String.IsNullOrEmpty(tag) || tag.Length > 128)
            return null;
        var match = TagPattern.Match(tag);
        if (!match.Success)
            return null;
        var fields = new List<string> { match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value };
        if (match.Groups[4].Success)
            foreach (var part in match.Groups[4].Value.Split('.'))
            {
                if (part.Length > 1 && part[0] == '0' && Numeric(part))
                    return null;
                fields.Add(part);
            }
        return fields.ToArray();
    }

    static int Compare(string[] left, string[] right)
    {
        for (int i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            bool a = Numeric(left[i]), b = Numeric(right[i]);
            if (a != b)
                return a ? -1 : 1;
            if (a && left[i].Length != right[i].Length)
                return left[i].Length.CompareTo(right[i].Length);
            int order = String.CompareOrdinal(left[i], right[i]);
            if (order != 0)
                return order;
        }
        if (left.Length == right.Length)
            return 0;
        if (left.Length == 3 || right.Length == 3)
            return left.Length == 3 ? 1 : -1;
        return left.Length.CompareTo(right.Length);
    }

    static string Latest(string json)
    {
        var serializer = new JavaScriptSerializer { MaxJsonLength = MaximumBytes, RecursionLimit = 32 };
        var releases = serializer.DeserializeObject(json) as IList;
        if (releases == null)
            throw new InvalidDataException("Expected a release list.");
        string bestTag = "";
        var best = Parse(Version);
        foreach (var item in releases)
        {
            var release = item as Dictionary<string, object>;
            object tag, draft;
            if (release == null || !release.TryGetValue("tag_name", out tag))
                throw new InvalidDataException("Invalid release record.");
            if (release.TryGetValue("draft", out draft) && !Object.Equals(draft, false))
                continue;
            var candidate = Parse(tag as string);
            if (candidate == null || Compare(candidate, best) <= 0)
                continue;
            best = candidate;
            bestTag = (string)tag;
        }
        return bestTag;
    }

#if TEST
    public static void Test()
    {
        if (Latest("[]") != "" ||
            Latest("[{\"tag_name\":\"v" + Version + "+build.1\"},{\"tag_name\":\"0.0.9\"}]") != "" ||
            Latest("[{\"tag_name\":\"v9.0.0\",\"draft\":true},{\"tag_name\":\"v1.0.0-beta.2\"}," +
                   "{\"tag_name\":\"v1.0.0-beta.10\",\"prerelease\":true}]") != "v1.0.0-beta.10" ||
            Latest("[{\"tag_name\":\"v1.0.0\"},{\"tag_name\":\"v1.0.0-rc.1\"}]") != "v1.0.0" ||
            Latest("[{\"tag_name\":\"https://invalid.example/\"},{\"tag_name\":\"1.00.0\"}," +
                   "{\"tag_name\":\"v1.0.0-beta.01\"}]") != "")
            throw new Exception("Unexpected release precedence.");
        bool invalid = false;
        try
        {
            Latest("{}");
        }
        catch (InvalidDataException)
        {
            invalid = true;
        }
        if (!invalid)
            throw new Exception("Non-list response was accepted.");
        bool bounded = false;
        try
        {
            using (var data = new MemoryStream(new byte[MaximumBytes + 1]))
                ReadBounded(data, Stopwatch.StartNew());
        }
        catch (InvalidDataException)
        {
            bounded = true;
        }
        if (!bounded)
            throw new Exception("Oversized response was accepted.");
        Console.WriteLine("PASS release precedence, drafts, invalid tags and response limits");
    }
#endif
}
