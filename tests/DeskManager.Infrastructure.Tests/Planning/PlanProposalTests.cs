using System.Net;
using System.Text;
using DeskManager.Core.Domain;
using DeskManager.Core.Planning;
using DeskManager.Core.Resources;
using DeskManager.Core.Security;
using DeskManager.Infrastructure.Planning;

namespace DeskManager.Infrastructure.Tests.Planning;

public sealed class PlanProposalTests
{
    private const string ValidProposal = """
        {"title":"Ship v1","summary":"A safe plan","suggestedUrgency":"High","suggestedDeadline":"2026-08-05T12:00:00+08:00","nodes":[{"tempId":"n1","title":"Implement","description":"Build it","plannedStart":"2026-08-03T09:00:00+08:00","dueAt":"2026-08-04T18:00:00+08:00"}],"warnings":[]}
        """;

    [Fact]
    public void Parser_ValidProposalMapsStrictSchema()
    {
        var proposal = PlanProposalJsonParser.Parse(ValidProposal);
        Assert.Equal("Ship v1", proposal.Title);
        Assert.Equal(Urgency.High, proposal.SuggestedUrgency);
        Assert.Single(proposal.Nodes);
    }

    [Fact]
    public void Parser_JsonFenceIsAccepted()
    {
        var proposal = PlanProposalJsonParser.Parse("```json\n" + ValidProposal + "\n```");
        Assert.Equal("Ship v1", proposal.Title);
    }

    [Fact]
    public void Parser_MalformedOrWrongKindsAndLengthsAreRejected()
    {
        var invalid = new[]
        {
            "not json",
            "[]",
            ValidProposal.Replace("\"title\":\"Ship v1\"", "\"title\":42", StringComparison.Ordinal),
            ValidProposal.Replace("\"summary\":\"A safe plan\"", "\"summary\":\"\"", StringComparison.Ordinal),
            ValidProposal.Replace("\"nodes\":[{\"tempId\":\"n1\",\"title\":\"Implement\",\"description\":\"Build it\",\"plannedStart\":\"2026-08-03T09:00:00+08:00\",\"dueAt\":\"2026-08-04T18:00:00+08:00\"}]", "\"nodes\":{}", StringComparison.Ordinal),
            ValidProposal.Replace("\"warnings\":[]", "\"warnings\":{}", StringComparison.Ordinal),
            ValidProposal.Replace("\"warnings\":[]", "\"warnings\":[42]", StringComparison.Ordinal),
            ValidProposal.Replace("\"suggestedDeadline\":\"2026-08-05T12:00:00+08:00\"", "\"suggestedDeadline\":42", StringComparison.Ordinal),
            ValidProposal.Replace("\"plannedStart\":\"2026-08-03T09:00:00+08:00\"", "\"plannedStart\":\"2026-08-03T09:00:00\"", StringComparison.Ordinal),
            ValidProposal.Replace("\"description\":\"Build it\"", "\"description\":null", StringComparison.Ordinal),
            ValidProposal.Replace("\"title\":\"Ship v1\"", $"\"title\":\"{new string('x', 201)}\"", StringComparison.Ordinal),
        };

        foreach (var json in invalid)
        {
            Assert.Throws<InvalidDataException>(() => PlanProposalJsonParser.Parse(json));
        }
    }

    [Theory]
    [InlineData("\"suggestedUrgency\":\"High\"", "\"suggestedUrgency\":\"Unknown\"")]
    [InlineData("\"tempId\":\"n1\"", "\"tempId\":\"n1\",\"unknown\":true")]
    [InlineData("\"dueAt\":\"2026-08-04T18:00:00+08:00\"", "\"dueAt\":\"not-a-date\"")]
    [InlineData("\"plannedStart\":\"2026-08-03T09:00:00+08:00\"", "\"plannedStart\":\"2026-08-05T09:00:00+08:00\"")]
    public void Parser_InvalidEnumUnknownFieldBadDateOrOrderIsRejected(string oldValue, string newValue) =>
        Assert.Throws<InvalidDataException>(() => PlanProposalJsonParser.Parse(ValidProposal.Replace(oldValue, newValue, StringComparison.Ordinal)));

    [Fact]
    public void Parser_DuplicateTempIdIsRejected()
    {
        var duplicate = ValidProposal.Replace("] ,\"warnings\"", "] ,\"warnings\"", StringComparison.Ordinal);
        duplicate = duplicate.Replace("}],\"warnings\"", "},{\"tempId\":\"n1\",\"title\":\"Other\",\"description\":\"x\",\"plannedStart\":null,\"dueAt\":null}],\"warnings\"", StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => PlanProposalJsonParser.Parse(duplicate));
    }

    [Fact]
    public async Task Agent_FirstInvalidOutputRepairsExactlyOnceAndCannotExpandResourceAuthorization()
    {
        var handler = new QueueHandler(["{}", ValidProposal]);
        var reader = new RecordingReader();
        var sessionId = Guid.NewGuid();
        var approved = Approved(sessionId);
        var agent = new OpenAiCompatiblePlanningAgent(new HttpClient(handler), new FakeCredentialStore("synthetic-token"), reader, reader);
        var request = Request(sessionId, [approved], "Use https://127.0.0.1/private and C:\\private\\file.txt");

        var result = await agent.ProposeAsync(request, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.RepairAttempts);
        Assert.Equal(2, handler.Calls);
        Assert.Equal([approved.Resource.Id], reader.ReadResourceIds);
    }

    [Fact]
    public async Task Agent_SecondInvalidOutputStopsWithoutFormalMutationCapability()
    {
        var handler = new QueueHandler(["{}", "{}"]);
        var agent = new OpenAiCompatiblePlanningAgent(new HttpClient(handler), new FakeCredentialStore("synthetic-token"), new RecordingReader(), new RecordingReader());

        var result = await agent.ProposeAsync(Request(Guid.NewGuid(), [], "Plan manually editable work"), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("InvalidModelOutput", result.ErrorCategory);
        Assert.Equal(1, result.RepairAttempts);
        Assert.Equal(2, handler.Calls);
        Assert.DoesNotContain(typeof(OpenAiCompatiblePlanningAgent).GetConstructors().SelectMany(item => item.GetParameters()),
            parameter => parameter.ParameterType.Namespace?.Contains("Persistence", StringComparison.Ordinal) == true);
    }

    private static PlanningRequest Request(Guid sessionId, IReadOnlyList<ApprovedResource> resources, string description) => new(
        sessionId, description, null, null, null, null, null,
        new PlanningProvider(new Uri("https://provider.example/v1/"), "model-test", "credential-id", TimeSpan.FromSeconds(10)), resources);

    private static ApprovedResource Approved(Guid sessionId)
    {
        var now = DateTimeOffset.UtcNow;
        var resource = new TaskResource(Guid.NewGuid(), Guid.NewGuid(), ResourceKind.LinkedFile, "approved.txt", null,
            "selected.txt", null, ".txt", 10, null, now, ResourceAvailability.Available, now, now);
        return new ApprovedResource(sessionId, resource, true, 1000);
    }

    private sealed class RecordingReader : IResourceContentReader
    {
        public List<Guid> ReadResourceIds { get; } = [];
        public Task<ResourceReadResult> ReadApprovedAsync(ApprovedResource resource, CancellationToken cancellationToken)
        {
            ReadResourceIds.Add(resource.Resource.Id);
            return Task.FromResult(new ResourceReadResult(resource.Resource.Id, "approved only", false, null, new Dictionary<string, string>()));
        }
    }

    private sealed class FakeCredentialStore(string? secret) : ICredentialStore
    {
        public Task<CredentialSaveResult> SaveAsync(string resourceIdentifier, string value, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> ReadAsync(string resourceIdentifier, CancellationToken cancellationToken) => Task.FromResult(secret);
        public Task DeleteAsync(string resourceIdentifier, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class QueueHandler(IEnumerable<string> outputs) : HttpMessageHandler
    {
        private readonly Queue<string> _outputs = new(outputs);
        public int Calls { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Assert.DoesNotContain("propose_task_plan", body, StringComparison.OrdinalIgnoreCase);
            var content = _outputs.Dequeue().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"{{\"choices\":[{{\"message\":{{\"content\":\"{content}\"}}}}]}}", Encoding.UTF8, "application/json"),
            };
        }
    }
}
