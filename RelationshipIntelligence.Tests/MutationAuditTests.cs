using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Moq;
using RelationshipIntelligence.AI;
using ServiceContracts;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// Every confirmed mutation must leave an audit entry: who, which tool,
    /// outcome, and a payload that is useful without leaking free text.
    /// </summary>
    public class MutationAuditTests
    {
        private readonly Mock<ILogger<MutatingToolAuditFilter>> _logger = new();
        private readonly Mock<ICurrentUserService> _currentUser = new();

        public MutationAuditTests()
        {
            _currentUser.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
        }

        // ---- payload summarization ------------------------------------------

        [Fact]
        public void Summarize_Null_IsEmptyObject()
        {
            AuditPayload.Summarize(null).Should().Be("{}");
        }

        [Fact]
        public void Summarize_KeepsIdsBooleansAndNumbers()
        {
            var personId = Guid.NewGuid();

            var summary = AuditPayload.Summarize(new KernelArguments
            {
                ["personId"] = personId,
                ["confirmed"] = true,
                ["count"] = 3
            });

            summary.Should().Contain(personId.ToString());
            summary.Should().Contain("true");
            summary.Should().Contain("3");
        }

        [Fact]
        public void Summarize_RedactsFreeText()
        {
            const string privateNote = "Salma is interviewing at a competitor and asked me to keep it quiet until March";

            var summary = AuditPayload.Summarize(new KernelArguments { ["detail"] = privateNote });

            summary.Should().NotContain("competitor");
            summary.Should().Contain("redacted");
        }

        [Fact]
        public void Summarize_KeepsShortTokens()
        {
            var summary = AuditPayload.Summarize(new KernelArguments { ["channel"] = "Email" });

            summary.Should().Contain("Email");
        }

        // ---- the filter ------------------------------------------------------

        private Kernel KernelWith(AuditProbe probe, string pluginName = "actions")
        {
            var kernel = Kernel.CreateBuilder().Build();
            kernel.Plugins.AddFromObject(probe, pluginName);
            kernel.FunctionInvocationFilters.Add(new MutatingToolAuditFilter(_currentUser.Object, _logger.Object));
            return kernel;
        }

        [Fact]
        public async Task Filter_MutatingCall_LogsOneAuditEntry()
        {
            var personId = Guid.NewGuid();

            await KernelWith(new AuditProbe()).InvokeAsync(
                "actions", "LogCall", new KernelArguments { ["personId"] = personId, ["confirmed"] = true });

            _logger.Verify(
                l => l.Log(
                    LogLevel.Information,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((state, _) =>
                        state.ToString()!.Contains("CopilotMutation")
                        && state.ToString()!.Contains("LogCall")
                        && state.ToString()!.Contains(personId.ToString())),
                    It.IsAny<Exception?>(),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
        }

        [Fact]
        public async Task Filter_ReadOnlyCall_LogsNothing()
        {
            await KernelWith(new AuditProbe(), pluginName: "people").InvokeAsync("people", "ReadOnly");

            _logger.Verify(
                l => l.Log(
                    It.IsAny<LogLevel>(),
                    It.IsAny<EventId>(),
                    It.IsAny<It.IsAnyType>(),
                    It.IsAny<Exception?>(),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Never);
        }

        [Fact]
        public async Task Filter_FailedMutation_LogsFailureAndRethrows()
        {
            var act = () => KernelWith(new AuditProbe()).InvokeAsync("actions", "Boom");

            await act.Should().ThrowAsync<InvalidOperationException>();

            _logger.Verify(
                l => l.Log(
                    LogLevel.Warning,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((state, _) =>
                        state.ToString()!.Contains("Boom") && state.ToString()!.Contains("failed")),
                    It.IsAny<Exception?>(),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
        }

        [Fact]
        public async Task Filter_ConfirmationRequired_IsLabeled()
        {
            await KernelWith(new AuditProbe()).InvokeAsync("actions", "NeedsConfirmation");

            _logger.Verify(
                l => l.Log(
                    LogLevel.Information,
                    It.IsAny<EventId>(),
                    It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("confirmation-required")),
                    It.IsAny<Exception?>(),
                    It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
                Times.Once);
        }

        public sealed class AuditProbe
        {
            [KernelFunction]
            public string LogCall(Guid personId, bool confirmed) => "{\"logged\":true}";

            [KernelFunction]
            public string ReadOnly() => "{}";

            [KernelFunction]
            public string Boom() => throw new InvalidOperationException("nope");

            [KernelFunction]
            public string NeedsConfirmation() => "{\"needsConfirmation\":true,\"prompt\":\"Confirm?\"}";
        }
    }
}
