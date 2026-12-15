#!/usr/bin/env dotnet
#:property PublishAot=false
#:include ../src/TranscrAI/Services/DocumentWorkflow.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs

using System.Text.Json;
using TranscrAI.Services;

static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
}

var transcript = new TranscriptDocument("Overleg", "nl", Guid.NewGuid(), [
    new(TimeSpan.Zero, "Microfoon · Spreker 1 · overlap", "Peter is vrijdag afwezig.") { OverlapSuggestion = "Dit is niet bevestigd." },
    new(TimeSpan.Zero, "Systeem · Spreker 2 · overlap", "Sandra verstuurt de offerte donderdag.")
]);

var response = """
    {
      "title":"Offerte",
      "sections":[{"heading":"Afspraak","text":"De offerte gaat naar de klant."},{"heading":"Overig","text":"  "}],
      "actions":[
        {"text":"Offerte versturen","owner":"Sandra","deadline":"donderdag","source":2},
        {"text":"Offerte versturen","owner":"Sandra","deadline":"donderdag","source":2},
        {"text":"Controleren","owner":"Peter","deadline":"vrijdag","source":2},
        {"text":"Kopie maken","owner":"Sandra","deadline":"vrijdag","source":2},
        {"text":"Bespreken","owner":"Sandra","deadline":"donderdag","source":99},
        {"text":"Archiveren","owner":"Peter","deadline":"vrijdag"}
      ],
      "tables":[], "chart":null
    }
    """;
var handler = new RecordedResponse(response);
using var http = new HttpClient(handler);
var service = new DocumentWorkflow(http, new OpenAiConnections());
Task<DocumentDraft> Generate(WorkflowChoice choice, string language) =>
    service.GenerateAsync(transcript, choice, language, OpenAiRoute.ApiKey, null, new("test", "test"), default);

Check(DocumentWorkflow.Choices.Select(choice => choice.Id)
    .SequenceEqual(["vergadernotulen", "gespreksverslag", "samenvatting"]), "Bestaande workflow-ID's");
foreach (var choice in DocumentWorkflow.Choices)
{
    foreach (var language in new[] { "nl", "en" })
    {
        var draft = await Generate(choice, language);
        Check(handler.Instructions.Contains(choice.Instructions), "Instructies van gekozen workflow");
        Check(handler.Instructions.Contains(language == "en" ? "het Engels" : "het Nederlands"), "Uitvoertaal");
        Check(handler.Input == DocumentWorkflow.Input(transcript), "Alleen de getoonde transcripttekst");
        Check(!handler.Input.Contains("Dit is niet bevestigd."), "Onbevestigde overlap blijft lokaal");
        Check(draft.Workflow == choice.Id && draft.WorkflowVersion == 2, "Workflowversie");
        Check(draft.Content.Sections.Length == 1, "Lege paragrafen weglaten");
        var actions = draft.Content.Actions;
        Check(actions.Length == 5, "Identieke acties één keer");
        Check(actions[0] == new DocumentAction("Offerte versturen", "Sandra", "donderdag"), "Bevestigde naam en termijn");
        Check(actions[1].Owner is null && actions[1].Deadline is null, "Geen gegevens uit de gelijktijdige andere bron");
        Check(actions[2].Owner == "Sandra" && actions[2].Deadline is null, "Velden apart verifiëren");
        Check(actions.Skip(3).All(a => a.Owner is null && a.Deadline is null), "Ongeldige of ontbrekende passage");
        Check(!JsonSerializer.Serialize(actions).Contains("Source"), "Bestaande opslagindeling");
    }
}

handler.Output = response.Replace("De offerte gaat naar de klant.", "");
try
{
    await Generate(DocumentWorkflow.Choices[0], "nl");
    throw new Exception("Leeg concept geaccepteerd");
}
catch (InvalidOperationException ex) when (ex.Message.Contains("geen tekst")) { }
Console.WriteLine("Alle controles van de documentworkflows zijn geslaagd.");

// Exercise request composition and the real stream parser without credentials or network access.
internal sealed class RecordedResponse(string output) : HttpMessageHandler
{
    public string Output { get; set; } = output;
    public string Instructions { get; private set; } = "";
    public string Input { get; private set; } = "";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        Instructions = body.RootElement.GetProperty("instructions").GetString()!;
        Input = body.RootElement.GetProperty("input")[0].GetProperty("content").GetString()!;
        var delta = JsonSerializer.Serialize(new { type = "response.output_text.delta", delta = Output });
        return new HttpResponseMessage
        {
            Content = new StringContent("data: " + delta + "\n\ndata: {\"type\":\"response.completed\"}\n\n")
        };
    }
}

public enum OpenAiRoute { ApiKey, ChatGpt }
public sealed class OpenAiConnections
{
    public Task<string> BearerAsync(OpenAiRoute route, string? clientId, CancellationToken token) => Task.FromResult("test");
}
public sealed record TranscriptDocument(string Title, string Language, Guid Revision, TranscriptSegment[] Segments);
