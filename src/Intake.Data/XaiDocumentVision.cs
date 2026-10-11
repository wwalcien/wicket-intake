using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Intake.Rules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Intake.Data;

public sealed class XaiDocumentVision : IDocumentVision
{
    public const string DefaultModel = "grok-4.7";
    private static readonly Uri Endpoint = new("https://api.x.ai/v1/responses");

    private const string PassportPrompt =
        "Read the passport bio page in the image. Copy only values that are printed. Use an empty string when a name, number, or country is unreadable. Use null when a date is unreadable. Dates are yyyy-MM-dd. Use the country name, such as Australia or Philippines, not a nationality adjective. Do not guess.";

    private const string ResumePrompt =
        "Read the CV or resume in the image. Return each work, study, or other period you can see. from and to are yyyy-MM, or to is present when the period is current. type is work, study, unemployed, homemaker, travel, retired, or other. credential and highest_credential are one of less_than_secondary, secondary, one_year, two_year, bachelors, two_or_more, masters, phd, or an empty string. study_load is full, part, or empty. paid is paid, unpaid, or empty. teer is 0, 1, 2, 3, 4, 5, or empty when no TEER is printed. hours_per_week is an integer or null. Use an empty string for any other unreadable text. Do not invent employers, schools, or dates.";

    private readonly HttpClient _http;
    private readonly string? _apiKey;
    private readonly string _model;
    private readonly ILogger<XaiDocumentVision> _log;

    public XaiDocumentVision(HttpClient http, IConfiguration config, ILogger<XaiDocumentVision> log)
        : this(http, ResolveKey(config), config["Vision:Model"], log)
    {
    }

    internal XaiDocumentVision(HttpClient http, string? apiKey, string? model, ILogger<XaiDocumentVision> log)
    {
        _http = http;
        _apiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
        _model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim();
        _log = log;
    }

    public async Task<DraftRules.Batch?> SeeAsync(string documentKey, string documentName, byte[] content, CancellationToken ct)
    {
        if (documentKey is not (DraftRules.PassportDocument or DraftRules.ResumeDocument))
            return null;
        var name = string.IsNullOrWhiteSpace(documentName) ? documentKey : documentName.Trim();
        if (_apiKey is null)
            return Failed(documentKey, name, DraftRules.MissingVisionKey);

        var pictures = PagePictures.Collect(content);
        if (pictures.Count == 0)
            return Failed(documentKey, name, DraftRules.NoScanPhoto(documentKey));

        var passport = documentKey == DraftRules.PassportDocument;
        var body = RequestBody(passport, pictures);
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        try
        {
            using var response = await _http.SendAsync(request, ct);
            var payload = await ReadBodyAsync(response, ct);
            if (!response.IsSuccessStatusCode)
            {
                _log.LogWarning("Vision read failed with status {Status}. {Detail}", (int)response.StatusCode, ShortError(payload));
                return Failed(documentKey, name, DraftRules.UnreadableScan);
            }

            var text = OutputText(payload);
            if (string.IsNullOrWhiteSpace(text))
            {
                _log.LogWarning("Vision read returned no text. Status {Status}.", (int)response.StatusCode);
                return Failed(documentKey, name, DraftRules.UnreadableScan);
            }

            return passport ? MapPassport(name, text) : MapResume(name, text);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _log.LogWarning("Vision read timed out.");
            return Failed(documentKey, name, DraftRules.UnreadableScan);
        }
        catch (HttpRequestException)
        {
            _log.LogWarning("Vision read could not reach the service.");
            return Failed(documentKey, name, DraftRules.UnreadableScan);
        }
    }

    private string RequestBody(bool passport, IReadOnlyList<PagePicture> pictures)
    {
        var content = new JsonArray();
        foreach (var picture in pictures)
        {
            content.Add(new JsonObject
            {
                ["type"] = "input_image",
                ["image_url"] = "data:" + picture.MediaType + ";base64," + Convert.ToBase64String(picture.Bytes),
                ["detail"] = "high"
            });
        }

        content.Add(new JsonObject
        {
            ["type"] = "input_text",
            ["text"] = passport ? PassportPrompt : ResumePrompt
        });
        var schema = JsonNode.Parse(passport ? PassportSchema : ResumeSchema);
        var root = new JsonObject
        {
            ["model"] = _model,
            ["store"] = false,
            ["input"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = content
                }
            },
            ["text"] = new JsonObject
            {
                ["format"] = new JsonObject
                {
                    ["type"] = "json_schema",
                    ["name"] = passport ? "passport_bio" : "resume_history",
                    ["strict"] = true,
                    ["schema"] = schema
                }
            }
        };
        return root.ToJsonString();
    }

    private DraftRules.Batch MapPassport(string name, string text)
    {
        try
        {
            var sight = JsonSerializer.Deserialize<DraftRules.PassportSight>(JsonObject(text), JsonOptions);
            return sight is null
                ? Failed(DraftRules.PassportDocument, name, DraftRules.UnreadableScan)
                : DraftRules.SeePassport(name, sight);
        }
        catch (JsonException)
        {
            _log.LogWarning("Vision passport text was not the expected JSON.");
            return Failed(DraftRules.PassportDocument, name, DraftRules.UnreadableScan);
        }
    }

    private DraftRules.Batch MapResume(string name, string text)
    {
        try
        {
            var sight = JsonSerializer.Deserialize<DraftRules.ResumeSight>(JsonObject(text), JsonOptions);
            return sight is null
                ? Failed(DraftRules.ResumeDocument, name, DraftRules.UnreadableScan)
                : DraftRules.SeeResume(name, sight);
        }
        catch (JsonException)
        {
            _log.LogWarning("Vision resume text was not the expected JSON.");
            return Failed(DraftRules.ResumeDocument, name, DraftRules.UnreadableScan);
        }
    }

    private static async Task<string> ReadBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        return text.Length <= 200_000 ? text : text[..200_000];
    }

    private static string OutputText(string payload)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (!doc.RootElement.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
                return "";
            foreach (var item in output.EnumerateArray())
            {
                if (!item.TryGetProperty("type", out var type) || type.GetString() != "message")
                    continue;
                if (!item.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var part in content.EnumerateArray())
                {
                    if (!part.TryGetProperty("type", out var partType) || partType.GetString() != "output_text")
                        continue;
                    if (!part.TryGetProperty("text", out var text))
                        continue;
                    if (text.ValueKind == JsonValueKind.String)
                        return text.GetString() ?? "";
                    return text.GetRawText();
                }
            }
        }
        catch (JsonException)
        {
            return "";
        }

        return "";
    }

    private static string JsonObject(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : text;
    }

    private static string ShortError(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return "";
        var slice = body.Length <= 4000 ? body : body[..4000];
        try
        {
            using var doc = JsonDocument.Parse(slice);
            if (doc.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.Object
                && error.TryGetProperty("message", out var message)
                && message.ValueKind == JsonValueKind.String)
            {
                var value = (message.GetString() ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
                return value.Length <= 160 ? value : value[..160];
            }
        }
        catch (JsonException)
        {
        }

        return "";
    }

    private static string? ResolveKey(IConfiguration config)
    {
        var configured = config["Vision:ApiKey"];
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();
        var env = Environment.GetEnvironmentVariable("XAI_API_KEY");
        return string.IsNullOrWhiteSpace(env) ? null : env.Trim();
    }

    private static DraftRules.Batch Failed(string documentKey, string name, string failure) =>
        new(documentKey, name, Array.Empty<DraftRules.Proposal>(), failure);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private const string PassportSchema = """
    {
      "type": "object",
      "additionalProperties": false,
      "required": ["family_name", "given_names", "date_of_birth", "passport_number", "issue_date", "expiry_date", "nationality", "issuing_country"],
      "properties": {
        "family_name": { "type": "string", "description": "Surname as printed. Empty string if unreadable." },
        "given_names": { "type": "string", "description": "Given names as printed. Empty string if unreadable." },
        "date_of_birth": { "type": ["string", "null"], "format": "date", "description": "yyyy-MM-dd, or null if unreadable." },
        "passport_number": { "type": "string", "description": "Passport number. Empty string if unreadable." },
        "issue_date": { "type": ["string", "null"], "format": "date", "description": "yyyy-MM-dd, or null if unreadable." },
        "expiry_date": { "type": ["string", "null"], "format": "date", "description": "yyyy-MM-dd, or null if unreadable." },
        "nationality": { "type": "string", "description": "Country name, such as Australia. Empty string if unreadable." },
        "issuing_country": { "type": "string", "description": "Issuing country name. Empty string if it is not printed." }
      }
    }
    """;

    private const string ResumeSchema = """
    {
      "type": "object",
      "additionalProperties": false,
      "required": ["entries", "highest_credential"],
      "properties": {
        "highest_credential": { "type": "string", "description": "Highest credential token, or an empty string." },
        "entries": {
          "type": "array",
          "items": {
            "type": "object",
            "additionalProperties": false,
            "required": ["type", "from", "to", "city", "country", "employer", "job_title", "institution", "program", "credential", "study_load", "hours_per_week", "paid", "teer", "note"],
            "properties": {
              "type": { "type": "string", "enum": ["work", "study", "unemployed", "homemaker", "travel", "retired", "other"] },
              "from": { "type": "string", "description": "yyyy-MM" },
              "to": { "type": "string", "description": "yyyy-MM or present" },
              "city": { "type": "string" },
              "country": { "type": "string" },
              "employer": { "type": "string" },
              "job_title": { "type": "string" },
              "institution": { "type": "string" },
              "program": { "type": "string" },
              "credential": { "type": "string" },
              "study_load": { "type": "string" },
              "hours_per_week": { "type": ["integer", "null"] },
              "paid": { "type": "string" },
              "teer": { "type": "string" },
              "note": { "type": "string" }
            }
          }
        }
      }
    }
    """;
}
