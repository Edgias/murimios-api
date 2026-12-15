using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using EdgIQ.MurimiOS.Application.Common.Notifications;

namespace EdgIQ.MurimiOS.Infrastructure.Notifications;

public sealed record RenderedNotification(string Culture, string Subject, string TextBody, string HtmlBody);

/// <summary>
/// Renders the embedded plain-text and HTML templates under <c>Notifications/Templates/{culture}/</c>.
/// <c>{{key}}</c> inserts a value (HTML-encoded in the HTML body); <c>{{#key}}...{{/key}}</c> keeps the
/// enclosed text only when the value is not empty. Lookup tries the requested culture, its parent
/// cultures, then English, so adding a language is adding a folder.
/// </summary>
public sealed partial class NotificationTemplateRenderer
{
    public const string DefaultCulture = "en";
    private const string ResourcePrefix = "MurimiOS.NotificationTemplates.";

    private readonly Assembly assembly;
    private readonly IReadOnlyDictionary<string, string> resources;
    private readonly ConcurrentDictionary<string, string> cache = new(StringComparer.Ordinal);

    public NotificationTemplateRenderer() : this(typeof(NotificationTemplateRenderer).Assembly) { }

    internal NotificationTemplateRenderer(Assembly assembly)
    {
        this.assembly = assembly;
        resources = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .ToDictionary(name => name[ResourcePrefix.Length..].Replace('\\', '/').ToLowerInvariant(), name => name, StringComparer.Ordinal);
    }

    public IReadOnlyCollection<string> AvailableTemplates => resources.Keys.ToArray();

    public RenderedNotification Render(NotificationMessage message)
    {
        string key = message.TemplateKey.Trim().ToLowerInvariant();
        string culture = ResolveCulture(key, message.Culture);
        string subject = Apply(Load(culture, key, "subject.txt"), message.Values, html: false).Trim();
        subject = subject.Replace('\r', ' ').Replace('\n', ' ');
        return new RenderedNotification(
            culture,
            subject,
            Apply(Load(culture, key, "txt"), message.Values, html: false),
            Apply(Load(culture, key, "html"), message.Values, html: true));
    }

    private string ResolveCulture(string key, string? requested)
    {
        foreach (string candidate in CultureChain(requested))
        {
            if (resources.ContainsKey($"{candidate}/{key}.subject.txt")) return candidate;
        }
        throw new InvalidOperationException($"No notification template '{key}' exists.");
    }

    private static IEnumerable<string> CultureChain(string? requested)
    {
        if (!string.IsNullOrWhiteSpace(requested))
        {
            CultureInfo? culture = null;
            try { culture = CultureInfo.GetCultureInfo(requested.Trim()); }
            catch (CultureNotFoundException) { }
            for (; culture is not null && !string.IsNullOrEmpty(culture.Name); culture = culture.Parent)
                yield return culture.Name.ToLowerInvariant();
        }
        yield return DefaultCulture;
    }

    private string Load(string culture, string key, string extension)
    {
        string path = $"{culture}/{key}.{extension}";
        return cache.GetOrAdd(path, p =>
        {
            if (!resources.TryGetValue(p, out string? resource))
                throw new InvalidOperationException($"Notification template file '{p}' is missing.");
            using Stream stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"Notification template file '{p}' is missing.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        });
    }

    private static string Apply(string template, IReadOnlyDictionary<string, string> values, bool html)
    {
        string withSections = SectionPattern().Replace(template, match =>
            values.TryGetValue(match.Groups["key"].Value, out string? value) && !string.IsNullOrEmpty(value)
                ? match.Groups["content"].Value
                : string.Empty);
        return ValuePattern().Replace(withSections, match =>
        {
            string key = match.Groups["key"].Value;
            if (!values.TryGetValue(key, out string? value))
                throw new InvalidOperationException($"The notification template needs a value for '{key}'.");
            return html ? WebUtility.HtmlEncode(value) : value;
        });
    }

    [GeneratedRegex(@"\{\{#(?<key>[A-Za-z0-9_]+)\}\}(?<content>.*?)\{\{/\k<key>\}\}", RegexOptions.Singleline)]
    private static partial Regex SectionPattern();

    [GeneratedRegex(@"\{\{(?<key>[A-Za-z0-9_]+)\}\}")]
    private static partial Regex ValuePattern();
}
