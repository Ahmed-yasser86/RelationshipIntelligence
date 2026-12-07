using FluentAssertions;
using Moq;
using RelationshipIntelligence.AI;
using ServiceContracts;
using ServiceContracts.DTOs;
using ServiceContracts.DTOs.EventDTOs;
using ServiceContracts.DTOs.MeetingDTOs;
using ServiceContracts.DTOs.MemoryDTOs;
using ServiceContracts.DTOs.OrganizationDTOs;
using ServiceContracts.DTOs.OutreachDTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// Pins the exact JSON every capability puts on the wire. The model reads
    /// these payloads by property name, so replacing anonymous objects with
    /// typed envelopes must be a pure refactor: these snapshots are green
    /// before and after.
    /// </summary>
    public class RelationshipToolWireFormatTests
    {
        private static readonly Guid PersonA = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        private static readonly Guid PersonB = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
        private static readonly Guid PersonC = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc");
        private static readonly Guid MeetingA = Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd");
        private static readonly Guid BatchA = Guid.Parse("eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee");
        private static readonly Guid DraftA = Guid.Parse("ffffffff-ffff-4fff-8fff-ffffffffffff");
        private static readonly DateTime Stamp = new(2026, 9, 12, 8, 30, 0, DateTimeKind.Utc);

        private readonly Mock<IRelationshipScoringService> _scoring = new();
        private readonly Mock<IPersonGetterService> _persons = new();
        private readonly Mock<IRelationshipMemoryService> _memory = new();
        private readonly Mock<IMeetingService> _meetings = new();

        // ---- helpers -------------------------------------------------------

        private static string Canonical(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return Canonical(doc.RootElement);
        }

        private static string Canonical(JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.Object => "{" + string.Join(",", element.EnumerateObject()
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => JsonSerializer.Serialize(p.Name) + ":" + Canonical(p.Value))) + "}",
            JsonValueKind.Array => "[" + string.Join(",", element.EnumerateArray().Select(Canonical)) + "]",
            JsonValueKind.String => JsonSerializer.Serialize(element.GetString()),
            _ => element.GetRawText()
        };

        private static void AssertWire(string actual, string expected)
        {
            var actualCanonical = Canonical(actual);
            var expectedCanonical = Canonical(expected);
            if (!string.Equals(actualCanonical, expectedCanonical, StringComparison.Ordinal))
                throw new Xunit.Sdk.XunitException(
                    $"Tool wire format changed.{Environment.NewLine}Expected: {expectedCanonical}{Environment.NewLine}Actual:   {actualCanonical}");
        }

        private static ContactsManger.Core.DTOs.PersonDTOs.PersonViewDTO PersonView(Guid id, string name) => new()
        {
            PersonId = id,
            Name = name,
            Circles = new List<CircleResponse>(),
            ContactItemRoles = new List<ContactItemRoleResponse>()
        };

        private static RelationshipHealthResponse Health(Guid id, string name) => new()
        {
            PersonId = id,
            Name = name,
            Band = "AtRisk"
        };

        // ---- people --------------------------------------------------------

        [Fact]
        public async Task GetPerson_InvalidId_ReturnsErrorEnvelope()
        {
            var raw = await new PeopleTools(_persons.Object, Mock.Of<IPersonSearcherService>(), _scoring.Object)
                .GetPersonAsync("not-a-guid");

            AssertWire(raw, """{"error":"Invalid person id."}""");
        }

        [Fact]
        public async Task GetPerson_UnknownId_ReturnsNotObservedEnvelope()
        {
            _persons.Setup(p => p.GetPersonByPersonId(It.IsAny<Guid?>())).ReturnsAsync((PersonRespones?)null);

            var raw = await new PeopleTools(_persons.Object, Mock.Of<IPersonSearcherService>(), _scoring.Object)
                .GetPersonAsync(PersonA.ToString());

            AssertWire(raw, """{"observed":false,"note":"No such contact."}""");
        }

        [Fact]
        public async Task SearchPeople_EmptyQuery_ReturnsEmptyArray()
        {
            var raw = await new PeopleTools(_persons.Object, Mock.Of<IPersonSearcherService>(), _scoring.Object)
                .SearchPeopleAsync("  ");

            AssertWire(raw, "[]");
        }

        [Fact]
        public async Task SearchPeople_WireFormat()
        {
            var searcher = new Mock<IPersonSearcherService>();
            searcher.Setup(s => s.SearchPersonsBy_Batched("Mohamed", "Name", 1, 10))
                .ReturnsAsync(new PagedResult<ContactsManger.Core.DTOs.PersonDTOs.PersonViewDTO>
                {
                    Items = new List<ContactsManger.Core.DTOs.PersonDTOs.PersonViewDTO>
                    {
                        new()
                        {
                            PersonId = PersonA,
                            Name = "Mohamed Farouk",
                            Circles = new List<CircleResponse> { new() { Name = "Proceedit" } },
                            ContactItemRoles = new List<ContactItemRoleResponse> { new() { Role = "Engineer" } }
                        }
                    },
                    TotalCount = 1
                });

            var raw = await new PeopleTools(_persons.Object, searcher.Object, _scoring.Object)
                .SearchPeopleAsync(" Mohamed ");

            AssertWire(raw, $$"""
                [{"personId":"{{PersonA}}","name":"Mohamed Farouk","organizations":["Proceedit"],"roles":["Engineer"]}]
                """);
        }

        [Fact]
        public async Task ListOrganizationMembers_WireFormat()
        {
            var searcher = new Mock<IPersonSearcherService>();
            searcher.Setup(s => s.SearchPersonsByCompositeFilter(
                    It.IsAny<ContactsManger.Core.DTOs.PersonDTOs.PersonCompositeFilter>(), 1, 200))
                .ReturnsAsync(new PagedResult<ContactsManger.Core.DTOs.PersonDTOs.PersonViewDTO>
                {
                    Items = new List<ContactsManger.Core.DTOs.PersonDTOs.PersonViewDTO>
                    {
                        PersonView(PersonA, "Member One")
                    },
                    TotalCount = 16
                });

            var raw = await new PeopleTools(_persons.Object, searcher.Object, _scoring.Object)
                .ListOrganizationMembersAsync(" Proceedit ");

            AssertWire(raw, $$"""
                {"observed":true,"organization":"Proceedit","count":16,"members":[{"personId":"{{PersonA}}","name":"Member One","organizations":[],"roles":[]}]}
                """);
        }

        [Fact]
        public async Task ListOrganizationMembers_Empty_ReturnsCountObservation()
        {
            var searcher = new Mock<IPersonSearcherService>();
            searcher.Setup(s => s.SearchPersonsByCompositeFilter(
                    It.IsAny<ContactsManger.Core.DTOs.PersonDTOs.PersonCompositeFilter>(), 1, 200))
                .ReturnsAsync(new PagedResult<ContactsManger.Core.DTOs.PersonDTOs.PersonViewDTO>
                {
                    Items = new List<ContactsManger.Core.DTOs.PersonDTOs.PersonViewDTO>(),
                    TotalCount = 0
                });

            var raw = await new PeopleTools(_persons.Object, searcher.Object, _scoring.Object)
                .ListOrganizationMembersAsync("Nonexistent Corp");

            AssertWire(raw, """{"observed":true,"count":0,"note":"Nobody in your network is listed at 'Nonexistent Corp'."}""");
        }

        [Fact]
        public async Task ListOrganizationMembers_MissingName_ReturnsError()
        {
            var raw = await new PeopleTools(_persons.Object, Mock.Of<IPersonSearcherService>(), _scoring.Object)
                .ListOrganizationMembersAsync(" ");

            AssertWire(raw, """{"error":"Organization name is required."}""");
        }

        [Fact]
        public async Task QueryContacts_WireFormat_PreservesStateAndNullState()
        {
            var searcher = new Mock<IPersonSearcherService>();
            searcher.Setup(s => s.SearchPersonsByCompositeFilter(
                    It.IsAny<ContactsManger.Core.DTOs.PersonDTOs.PersonCompositeFilter>(), 1, 50))
                .ReturnsAsync(new PagedResult<ContactsManger.Core.DTOs.PersonDTOs.PersonViewDTO>
                {
                    Items = new List<ContactsManger.Core.DTOs.PersonDTOs.PersonViewDTO>
                    {
                        PersonView(PersonA, "Sara"),
                        PersonView(PersonB, "Omar")
                    },
                    TotalCount = 2
                });
            _scoring.Setup(s => s.GetQueueAsync(200)).ReturnsAsync(new List<RelationshipHealthResponse>
            {
                new()
                {
                    PersonId = PersonA,
                    Name = "Sara",
                    Band = "AtRisk",
                    UrgencyScore = 74.4,
                    LastContactAtUtc = Stamp
                }
            });

            var raw = await new PeopleTools(_persons.Object, searcher.Object, _scoring.Object)
                .QueryContactsAsync();

            AssertWire(raw, $$$"""
                {"observed":true,"count":2,"members":[
                  {"personId":"{{{PersonA}}}","name":"Sara","organizations":[],"roles":[],"state":{"band":"AtRisk","urgency":74,"lastContactAtUtc":"2026-09-12T08:30:00Z"}},
                  {"personId":"{{{PersonB}}}","name":"Omar","organizations":[],"roles":[],"state":null}
                ]}
                """);
        }

        [Fact]
        public async Task SearchRelationships_EmptyQuery_ReturnsEmptyArray()
        {
            var raw = await new PeopleTools(_persons.Object, Mock.Of<IPersonSearcherService>(), _scoring.Object)
                .SearchRelationshipsAsync("  ");

            AssertWire(raw, "[]");
        }

        [Fact]
        public async Task SearchRelationships_WireFormat()
        {
            var searcher = new Mock<IPersonSearcherService>();
            searcher.Setup(s => s.SearchPersonsBy_Batched("Sara", "Name", 1, 10))
                .ReturnsAsync(new PagedResult<ContactsManger.Core.DTOs.PersonDTOs.PersonViewDTO>
                {
                    Items = new List<ContactsManger.Core.DTOs.PersonDTOs.PersonViewDTO>
                    {
                        PersonView(PersonA, "Sara")
                    },
                    TotalCount = 1
                });
            _scoring.Setup(s => s.GetQueueAsync(200)).ReturnsAsync(new List<RelationshipHealthResponse>
            {
                new()
                {
                    PersonId = PersonA,
                    Name = "Sara",
                    Band = "Drifting",
                    UrgencyScore = 42.5,
                    LastContactAtUtc = Stamp
                }
            });

            var raw = await new PeopleTools(_persons.Object, searcher.Object, _scoring.Object)
                .SearchRelationshipsAsync("Sara");

            AssertWire(raw, $$$"""
                [{"personId":"{{{PersonA}}}","name":"Sara","organizations":[],"state":{"band":"Drifting","urgency":42,"lastContactAtUtc":"2026-09-12T08:30:00Z"}}]
                """);
        }

        // ---- scoring -------------------------------------------------------

        [Fact]
        public async Task ExplainAttentionSignal_WireFormat()
        {
            _scoring.Setup(s => s.GetQueueAsync(200)).ReturnsAsync(new List<RelationshipHealthResponse>
            {
                new()
                {
                    PersonId = PersonA,
                    Name = "Salma",
                    Band = "AtRisk",
                    UrgencyScore = 74.4,
                    InteractionCount = 12,
                    EvidenceStatus = "Established",
                    CadenceReferenceDays = 30,
                    SilenceDays = 45,
                    SilenceQuantile = 0.8,
                    IsBridge = true,
                    UpcomingEvents = new List<EventOccurrenceDto>
                    {
                        new() { Title = "Birthday", InDays = 3 }
                    }
                }
            });

            var raw = await new ScoringTools(_scoring.Object).ExplainAttentionSignalAsync(PersonA.ToString());

            AssertWire(raw, """
                {"name":"Salma","band":"AtRisk","urgency":74,"interactions":12,"evidence":"Established","rhythm":"~30 days","silence":"45 days","quantile":"longer than 80% of past gaps","bridge":true,"upcomingEvents":["Birthday in 3d"]}
                """);
        }

        [Fact]
        public async Task GetCadenceAnalysis_WireFormat()
        {
            _scoring.Setup(s => s.GetQueueAsync(200)).ReturnsAsync(new List<RelationshipHealthResponse>
            {
                new()
                {
                    PersonId = PersonA,
                    Name = "Salma",
                    Band = "AtRisk",
                    UrgencyScore = 74.4,
                    EvidenceStatus = "Established",
                    CadenceReferenceDays = 30,
                    SilenceDays = 45,
                    LastContactAtUtc = DateTime.UtcNow.AddDays(-45)
                }
            });

            var raw = await new ScoringTools(_scoring.Object).GetCadenceAnalysisAsync(PersonA.ToString());

            AssertWire(raw, """
                {"referenceDays":30,"measured":true,"silenceDays":45,"pastRhythm":true,"ratio":1.5,"interpretation":"Silence has passed the usual rhythm; attention is justified by the data."}
                """);
        }

        [Fact]
        public async Task GetRelationshipChanges_WireFormat()
        {
            _scoring.Setup(s => s.GetQueueAsync(200)).ReturnsAsync(new List<RelationshipHealthResponse>
            {
                new()
                {
                    PersonId = PersonA,
                    Name = "Salma",
                    Band = "AtRisk",
                    UrgencyScore = 74.4,
                    InteractionCount = 12
                }
            });
            _scoring.Setup(s => s.GetHistoryAsync(PersonA)).ReturnsAsync(new RelationshipStateHistoryResponse
            {
                PersonId = PersonA,
                Points = new List<RelationshipStateHistoryPoint>
                {
                    new() { TakenAtUtc = Stamp, TieStrength = 1.5, UrgencyScore = 60, Band = "Drifting" }
                }
            });

            var raw = await new ScoringTools(_scoring.Object).GetRelationshipChangesAsync(PersonA.ToString());

            AssertWire(raw, $$"""
                {"name":"Salma","current":{"band":"AtRisk","urgency":74,"interactionCount":12},"snapshots":{"personId":"{{PersonA}}","points":[{"takenAtUtc":"2026-09-12T08:30:00Z","tieStrength":1.5,"urgencyScore":60,"band":"Drifting"}]},"note":"Band and urgency reflect the latest recomputation; snapshots show the path."}
                """);
        }

        [Fact]
        public async Task FindRelationshipsOutsideCadence_WireFormat()
        {
            _scoring.Setup(s => s.GetQueueAsync(200)).ReturnsAsync(new List<RelationshipHealthResponse>
            {
                new()
                {
                    PersonId = PersonA,
                    Name = "Salma",
                    Band = "AtRisk",
                    UrgencyScore = 74.4,
                    SilenceDays = 40,
                    CadenceReferenceDays = 30,
                    LastContactAtUtc = DateTime.UtcNow.AddDays(-40)
                }
            });

            var raw = await new ScoringTools(_scoring.Object).FindRelationshipsOutsideCadenceAsync();

            AssertWire(raw, $$"""
                [{"personId":"{{PersonA}}","name":"Salma","band":"AtRisk","silenceDays":40,"rhythmDays":30,"ratio":1.3}]
                """);
        }

        [Fact]
        public async Task FindRecentRelationshipChanges_WireFormat()
        {
            _scoring.Setup(s => s.GetQueueAsync(200)).ReturnsAsync(new List<RelationshipHealthResponse>
            {
                new()
                {
                    PersonId = PersonA,
                    Name = "Salma",
                    Band = "AtRisk",
                    UrgencyScore = 74.4,
                    SilenceQuantile = 0.8
                }
            });

            var raw = await new ScoringTools(_scoring.Object).FindRecentRelationshipChangesAsync();

            AssertWire(raw, $$"""
                [{"personId":"{{PersonA}}","name":"Salma","band":"AtRisk","urgency":74,"silenceVsHistory":"longer than 80% of past gaps"}]
                """);
        }

        [Fact]
        public async Task GetRelationshipState_UnknownId_ReturnsNotObservedEnvelope()
        {
            _scoring.Setup(s => s.GetQueueAsync(200)).ReturnsAsync(new List<RelationshipHealthResponse>());

            var raw = await new ScoringTools(_scoring.Object).GetRelationshipStateAsync(PersonA.ToString());

            AssertWire(raw, """{"observed":false,"note":"No scored state. The person may be unscored or unknown."}""");
        }

        [Fact]
        public async Task ExplainAttentionSignal_UnknownId_ReturnsNotObservedEnvelope()
        {
            _scoring.Setup(s => s.GetQueueAsync(200)).ReturnsAsync(new List<RelationshipHealthResponse>());

            var raw = await new ScoringTools(_scoring.Object).ExplainAttentionSignalAsync(PersonA.ToString());

            AssertWire(raw, """{"observed":false,"note":"Not currently in the attention queue."}""");
        }

        [Fact]
        public async Task ScoringTools_InvalidId_ReturnsErrorEnvelope()
        {
            var tools = new ScoringTools(_scoring.Object);
            AssertWire(await tools.ExplainAttentionSignalAsync("nope"), """{"error":"Invalid person id."}""");
            AssertWire(await tools.GetCadenceAnalysisAsync("nope"), """{"error":"Invalid person id."}""");
            AssertWire(await tools.GetRelationshipChangesAsync("nope"), """{"error":"Invalid person id."}""");
            AssertWire(await tools.GetRelationshipStateAsync("nope"), """{"error":"Invalid person id."}""");
            AssertWire(await tools.GetRelationshipTimelineAsync("nope"), """{"error":"Invalid person id."}""");
        }

        // ---- events --------------------------------------------------------

        [Fact]
        public async Task FindUpcomingImportantEvents_WireFormat()
        {
            var events = new Mock<IEventService>();
            events.Setup(e => e.GetUpcomingAsync(14)).ReturnsAsync(new List<EventOccurrenceDto>
            {
                new() { PersonId = PersonA, PersonName = "Sara", Title = "Birthday", InDays = 3, Importance = 3 },
                new() { PersonId = PersonB, PersonName = null, Title = "Anniversary", InDays = 7, Importance = 2 }
            });
            _scoring.Setup(s => s.GetQueueAsync(200)).ReturnsAsync(new List<RelationshipHealthResponse>
            {
                new() { PersonId = PersonA, Name = "Sara", SilenceDays = 12, LastContactAtUtc = Stamp }
            });

            var raw = await new EventTools(events.Object, _scoring.Object).FindUpcomingImportantEventsAsync();

            AssertWire(raw, """
                [
                  {"personName":"Sara","title":"Birthday","inDays":3,"importance":3,"silence":"quiet for 12d"},
                  {"personName":null,"title":"Anniversary","inDays":7,"importance":2,"silence":"no contact recorded"}
                ]
                """);
        }

        // ---- memory --------------------------------------------------------

        [Fact]
        public async Task GetCommitments_Network_WireFormat()
        {
            _persons.Setup(p => p.GetAllPersons()).ReturnsAsync(new List<PersonRespones>
            {
                new() { PersonId = PersonA, Name = "Sara" },
                new() { PersonId = PersonB, Name = "Omar" }
            });
            _memory.Setup(m => m.ListForPersonAsync(PersonA)).ReturnsAsync(new List<MemoryEntryResponse>
            {
                new() { Kind = Entities.RelationshipMemoryKind.Commitment, Status = Entities.MemoryEntryStatus.Active, Title = "Send notes", Detail = null },
                new() { Kind = Entities.RelationshipMemoryKind.Fact, Status = Entities.MemoryEntryStatus.Active, Title = "Likes tea" }
            });
            _memory.Setup(m => m.ListForPersonAsync(PersonB)).ThrowsAsync(new KeyNotFoundException());

            var raw = await new MemoryTools(_memory.Object, _persons.Object).GetCommitmentsAsync();

            AssertWire(raw, """[{"person":"Sara","title":"Send notes","detail":null}]""");
        }

        [Fact]
        public async Task FindPendingFollowUps_WireFormat()
        {
            _persons.Setup(p => p.GetAllPersons()).ReturnsAsync(new List<PersonRespones>
            {
                new() { PersonId = PersonA, Name = "Sara" }
            });
            _memory.Setup(m => m.ListForPersonAsync(PersonA)).ReturnsAsync(new List<MemoryEntryResponse>
            {
                new() { Kind = Entities.RelationshipMemoryKind.Commitment, Status = Entities.MemoryEntryStatus.Active, Title = "Send notes", Detail = "About the proposal" }
            });

            var raw = await new MemoryTools(_memory.Object, _persons.Object).FindPendingFollowUpsAsync();

            AssertWire(raw, $$"""
                [{"person":"Sara","personId":"{{PersonA}}","title":"Send notes","detail":"About the proposal"}]
                """);
        }

        [Fact]
        public async Task FindPendingFollowUps_ForOnePerson_OnlyReturnsTheirCommitments()
        {
            _persons.Setup(p => p.GetAllPersons()).ReturnsAsync(new List<PersonRespones>
            {
                new() { PersonId = PersonA, Name = "Sara" },
                new() { PersonId = PersonB, Name = "Omar" }
            });
            _memory.Setup(m => m.ListForPersonAsync(PersonA)).ReturnsAsync(new List<MemoryEntryResponse>
            {
                new() { Kind = Entities.RelationshipMemoryKind.Commitment, Status = Entities.MemoryEntryStatus.Active, Title = "Send notes" }
            });
            _memory.Setup(m => m.ListForPersonAsync(PersonB)).ReturnsAsync(new List<MemoryEntryResponse>
            {
                new() { Kind = Entities.RelationshipMemoryKind.Commitment, Status = Entities.MemoryEntryStatus.Active, Title = "Other promise" }
            });

            var raw = await new MemoryTools(_memory.Object, _persons.Object).FindPendingFollowUpsAsync(PersonA.ToString());

            AssertWire(raw, $$"""
                [{"person":"Sara","personId":"{{PersonA}}","title":"Send notes","detail":null}]
                """);
        }

        [Fact]
        public async Task MemoryTools_InvalidId_ReturnsErrorEnvelope()
        {
            var tools = new MemoryTools(_memory.Object, _persons.Object);
            AssertWire(await tools.GetRelationshipContextAsync("nope"), """{"error":"Invalid person id."}""");
            AssertWire(await tools.GetRelationshipGoalsAsync("nope"), """{"error":"Invalid person id."}""");
            AssertWire(await tools.ListMemoriesAsync("nope"), """{"error":"Invalid person id."}""");
        }

        // ---- meetings ------------------------------------------------------

        [Fact]
        public async Task GetMeetingHistory_WireFormat()
        {
            var meeting = new MeetingResponse
            {
                MeetingId = MeetingA,
                Title = "Kickoff",
                OccurredAtUtc = Stamp,
                Status = Entities.MeetingStatus.Confirmed,
                People = new List<MeetingPersonDto> { new(), new() },
                Findings = new List<MeetingFindingDto> { new() }
            };
            _meetings.Setup(m => m.ListMeetingsForPersonAsync(PersonA)).ReturnsAsync(new List<MeetingResponse> { meeting });

            var raw = await new MeetingTools(_meetings.Object).GetMeetingHistoryAsync(PersonA.ToString());

            AssertWire(raw, $$"""
                [{"meetingId":"{{MeetingA}}","title":"Kickoff","occurredAtUtc":"2026-09-12T08:30:00Z","actualOccurredAtUtc":null,"status":{{(int)Entities.MeetingStatus.Confirmed}},"people":2,"findings":1}]
                """);
        }

        [Fact]
        public async Task ListMeetings_WireFormat_FiltersAndProjects()
        {
            _meetings.Setup(m => m.ListAsync()).ReturnsAsync(new List<MeetingResponse>
            {
                new()
                {
                    MeetingId = MeetingA,
                    Title = "Recent confirmed",
                    OccurredAtUtc = new DateTime(2026, 9, 12, 0, 0, 0, DateTimeKind.Utc),
                    Status = Entities.MeetingStatus.Confirmed,
                    People = new List<MeetingPersonDto> { new() },
                    Findings = new List<MeetingFindingDto>()
                },
                new()
                {
                    MeetingId = Guid.NewGuid(),
                    Title = "Old draft",
                    OccurredAtUtc = new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc),
                    Status = Entities.MeetingStatus.Draft
                }
            });

            var raw = await new MeetingTools(_meetings.Object).ListMeetingsAsync("", "Confirmed", "2026-09-01");

            AssertWire(raw, $$"""
                [{"meetingId":"{{MeetingA}}","title":"Recent confirmed","occurredAtUtc":"2026-09-12T00:00:00Z","actualOccurredAtUtc":null,"status":{{(int)Entities.MeetingStatus.Confirmed}},"people":1,"findings":0}]
                """);
        }

        [Fact]
        public async Task GetMeeting_UnknownId_ReturnsNotObservedEnvelope()
        {
            _meetings.Setup(m => m.GetAsync(MeetingA)).ThrowsAsync(new KeyNotFoundException());

            var raw = await new MeetingTools(_meetings.Object).GetMeetingAsync(MeetingA.ToString());

            AssertWire(raw, """{"observed":false,"note":"No such meeting."}""");
        }

        [Fact]
        public async Task GetMeetingHistory_UnknownPerson_ReturnsNotObservedEnvelope()
        {
            _meetings.Setup(m => m.ListMeetingsForPersonAsync(PersonA)).ThrowsAsync(new KeyNotFoundException());

            var raw = await new MeetingTools(_meetings.Object).GetMeetingHistoryAsync(PersonA.ToString());

            AssertWire(raw, """{"observed":false,"note":"No such contact."}""");
        }

        // ---- interactions --------------------------------------------------

        [Fact]
        public async Task InteractionTools_InvalidId_ReturnsErrorEnvelope()
        {
            var tools = new InteractionTools(Mock.Of<IInteractionService>());
            AssertWire(await tools.GetInteractionHistoryAsync("nope"), """{"error":"Invalid person id."}""");
            AssertWire(await tools.ListInteractionsAsync("nope"), """{"error":"Invalid person id."}""");
        }

        // ---- organizations -------------------------------------------------

        [Fact]
        public async Task ListOrganizations_WireFormat()
        {
            var orgs = new Mock<IOrganizationService>();
            orgs.Setup(o => o.GetAllAsync()).ReturnsAsync(new List<OrganizationResponse>
            {
                new() { CircleId = PersonC, Name = "Proceedit", MemberCount = 15 }
            });

            var raw = await new OrganizationTools(orgs.Object).ListOrganizationsAsync();

            AssertWire(raw, $$"""
                {"observed":true,"count":1,"organizations":[{"circleId":"{{PersonC}}","name":"Proceedit","memberCount":15}]}
                """);
        }

        [Fact]
        public async Task ListOrganizations_Unavailable_ReturnsError()
        {
            var raw = await new OrganizationTools().ListOrganizationsAsync();

            AssertWire(raw, """{"error":"Organization lookup is unavailable."}""");
        }

        // ---- outreach ------------------------------------------------------

        [Fact]
        public async Task ListOutreachBatches_WireFormat()
        {
            var outreach = new Mock<IOutreachService>();
            outreach.Setup(o => o.ListAsync()).ReturnsAsync(new List<OutreachBatchResponse>
            {
                new()
                {
                    OutreachBatchId = BatchA,
                    Intent = "Reconnect",
                    Channel = Entities.OutreachChannel.Email,
                    Status = Entities.BatchStatus.Draft,
                    CreatedAtUtc = Stamp,
                    Members = new List<OutreachBatchMemberDto>
                    {
                        new() { PersonId = PersonA, PersonName = "Sara", Reason = "Silent for 60 days", Excluded = false }
                    },
                    Drafts = new List<CommunicationDraftDto>
                    {
                        new()
                        {
                            CommunicationDraftId = DraftA,
                            PersonId = PersonA,
                            PersonName = null,
                            Channel = Entities.OutreachChannel.LinkedIn,
                            Status = Entities.DraftStatus.Draft
                        }
                    }
                }
            });

            var raw = await new OutreachTools(outreach.Object).ListOutreachBatchesAsync();

            AssertWire(raw, $$"""
                [{"outreachBatchId":"{{BatchA}}","intent":"Reconnect","channel":{{(int)Entities.OutreachChannel.Email}},"status":{{(int)Entities.BatchStatus.Draft}},"createdAtUtc":"2026-09-12T08:30:00Z","members":[{"personId":"{{PersonA}}","personName":"Sara","reason":"Silent for 60 days","excluded":false}],"drafts":[{"communicationDraftId":"{{DraftA}}","personId":"{{PersonA}}","personName":null,"channel":{{(int)Entities.OutreachChannel.LinkedIn}},"status":{{(int)Entities.DraftStatus.Draft}}}]}]
                """);
        }

        [Fact]
        public async Task ListOutreachBatches_Unavailable_ReturnsError()
        {
            var raw = await new OutreachTools().ListOutreachBatchesAsync();

            AssertWire(raw, """{"error":"Outreach lookup is unavailable."}""");
        }

        // ---- preferences ---------------------------------------------------

        [Fact]
        public async Task GetReminderState_WireFormat()
        {
            var preferences = new Mock<IRelationshipPreferenceService>();
            preferences.Setup(p => p.GetReminderStateAsync(PersonA)).ReturnsAsync("Due");

            var raw = await new PreferenceTools(preferences.Object).GetReminderStateAsync(PersonA.ToString());

            AssertWire(raw, $$"""{"personId":"{{PersonA}}","state":"Due"}""");
        }

        [Fact]
        public async Task GetReminderState_UnknownPerson_ReturnsNotObserved()
        {
            var preferences = new Mock<IRelationshipPreferenceService>();
            preferences.Setup(p => p.GetReminderStateAsync(PersonA)).ThrowsAsync(new KeyNotFoundException());

            var raw = await new PreferenceTools(preferences.Object).GetReminderStateAsync(PersonA.ToString());

            AssertWire(raw, """{"observed":false,"note":"No such contact."}""");
        }

        // ---- digest --------------------------------------------------------

        [Fact]
        public async Task GetDigest_WireFormat()
        {
            var digest = new Mock<IDigestService>();
            digest.Setup(d => d.BuildAsync(string.Empty)).ReturnsAsync(new DigestPayload
            {
                WeekStartUtc = new DateTime(2026, 9, 14, 0, 0, 0, DateTimeKind.Utc),
                NetworkHealth = 61.5,
                Entries = new List<DigestEntry>
                {
                    new()
                    {
                        Health = new RelationshipHealthResponse
                        {
                            PersonId = PersonA,
                            Name = "Salma El-Sayed",
                            Band = "AtRisk",
                            UrgencyScore = 74.4
                        },
                        Suggestion = "Ask how the crit notes progressed."
                    }
                }
            });

            var raw = await new DigestTools(digest.Object).GetDigestAsync();

            AssertWire(raw, $$"""
                {"weekStartUtc":"2026-09-14T00:00:00Z","networkHealth":61.5,"entries":[{"personId":"{{PersonA}}","personName":"Salma El-Sayed","band":"AtRisk","urgency":74,"suggestion":"Ask how the crit notes progressed."}]}
                """);
        }

        // ---- network -------------------------------------------------------

        [Fact]
        public async Task GetNetworkContext_WireFormat()
        {
            var network = new Mock<INetworkAnalysisService>();
            network.Setup(n => n.GetGraphAsync()).ReturnsAsync(new NetworkGraphResponse
            {
                Nodes = new List<NetworkNodeResponse>
                {
                    new() { PersonId = PersonA, Name = "Sara", Degree = 2, IsBridge = true, UrgencyScore = 50, EvidenceStatus = "Established" },
                    new() { PersonId = PersonB, Name = "Omar", Degree = 1, IsIsolated = false }
                },
                Edges = new List<NetworkEdgeResponse>
                {
                    new() { From = PersonA, To = PersonB, Reason = "Shared org" }
                }
            });

            var raw = await new NetworkTools(network.Object).GetNetworkContextAsync(PersonA.ToString());

            AssertWire(raw, $$"""
                {"node":{"personId":"{{PersonA}}","name":"Sara","degree":2,"isBridge":true,"isIsolated":false,"urgencyScore":50,"evidenceStatus":"Established"},"neighbors":[{"personId":"{{PersonB}}","name":"Omar","reason":"Shared org"}]}
                """);
        }

        [Fact]
        public async Task GetNetworkContext_UnknownPerson_ReturnsNotObserved()
        {
            var network = new Mock<INetworkAnalysisService>();
            network.Setup(n => n.GetGraphAsync()).ReturnsAsync(new NetworkGraphResponse());

            var raw = await new NetworkTools(network.Object).GetNetworkContextAsync(PersonC.ToString());

            AssertWire(raw, """{"observed":false,"note":"Person not present in the network graph."}""");
        }

        [Fact]
        public async Task GetLargestClusters_WireFormat_LargestFirst()
        {
            var network = new Mock<INetworkAnalysisService>();
            network.Setup(n => n.GetGraphAsync()).ReturnsAsync(new NetworkGraphResponse
            {
                Nodes = new List<NetworkNodeResponse>
                {
                    new() { PersonId = PersonA, Name = "Sara" },
                    new() { PersonId = PersonB, Name = "Omar" },
                    new() { PersonId = PersonC, Name = "Lina" }
                },
                Clusters = new List<List<Guid>>
                {
                    new() { PersonC },
                    new() { PersonA, PersonB }
                }
            });

            var raw = await new NetworkTools(network.Object).GetLargestClustersAsync(5);

            AssertWire(raw, """
                [{"size":2,"members":["Sara","Omar"]},{"size":1,"members":["Lina"]}]
                """);
        }

        // ---- review --------------------------------------------------------

        [Fact]
        public async Task GetPendingReview_WireFormat()
        {
            _persons.Setup(p => p.GetAllPersons()).ReturnsAsync(new List<PersonRespones>
            {
                new() { PersonId = PersonA, Name = "Sara" }
            });
            _memory.Setup(m => m.ListForPersonAsync(PersonA)).ReturnsAsync(new List<MemoryEntryResponse>
            {
                new() { Kind = Entities.RelationshipMemoryKind.Topic, Status = Entities.MemoryEntryStatus.Active, Provenance = Entities.MemoryProvenance.AiSuggested, Title = "Suggested topic" }
            });
            _meetings.Setup(m => m.ListAsync()).ReturnsAsync(new List<MeetingResponse>
            {
                new()
                {
                    Findings = new List<MeetingFindingDto>
                    {
                        new() { MappedPersonId = PersonB, MappedPersonName = "Omar", Kind = Entities.FindingKind.FollowUp, Status = Entities.FindingStatus.Suggested, Title = "Follow up" }
                    }
                }
            });

            var raw = await new ReviewTools(_persons.Object, _memory.Object, _meetings.Object).GetPendingReviewAsync();

            AssertWire(raw, $$"""
                [
                  {"type":"memory","person":"Sara","personId":"{{PersonA}}","kind":"Topic","title":"Suggested topic"},
                  {"type":"meeting","person":"Omar","personId":"{{PersonB}}","kind":"FollowUp","title":"Follow up"}
                ]
                """);
        }

        [Fact]
        public async Task GetPendingReview_NoProposals_ReturnsEmptyArray()
        {
            _persons.Setup(p => p.GetAllPersons()).ReturnsAsync(new List<PersonRespones>());
            _meetings.Setup(m => m.ListAsync()).ReturnsAsync(new List<MeetingResponse>());

            var raw = await new ReviewTools(_persons.Object, _memory.Object, _meetings.Object).GetPendingReviewAsync();

            AssertWire(raw, "[]");
        }

        // ---- typed envelopes -----------------------------------------------

        [Fact]
        public void TypedFailure_RoundTripsPinnedWireFormat()
        {
            AssertWire(
                ToolJson.Serialize(new ToolResults.Failure("Invalid person id.")),
                """{"error":"Invalid person id."}""");
        }

        [Fact]
        public void TypedObservation_RoundTripsPinnedWireFormat()
        {
            AssertWire(
                ToolJson.Serialize(new ToolResults.Observation(false, "No such contact.")),
                """{"observed":false,"note":"No such contact."}""");
        }

        [Fact]
        public void TypedScoringExplanation_RoundTripsPinnedWireFormat()
        {
            AssertWire(
                ToolJson.Serialize(new ToolResults.Scoring.AttentionExplanation(
                    "Salma", "AtRisk", 74, 12, "Established", "~30 days", "45 days",
                    "longer than 80% of past gaps", true, new[] { "Birthday in 3d" })),
                """{"name":"Salma","band":"AtRisk","urgency":74,"interactions":12,"evidence":"Established","rhythm":"~30 days","silence":"45 days","quantile":"longer than 80% of past gaps","bridge":true,"upcomingEvents":["Birthday in 3d"]}""");
        }

        [Fact]
        public void TypedReviewSuggestion_RoundTripsPinnedWireFormat()
        {
            AssertWire(
                ToolJson.Serialize(new ToolResults.Review.Suggestion("meeting", "Omar", PersonB, "FollowUp", "Follow up")),
                $$"""{"type":"meeting","person":"Omar","personId":"{{PersonB}}","kind":"FollowUp","title":"Follow up"}""");
        }
    }
}
