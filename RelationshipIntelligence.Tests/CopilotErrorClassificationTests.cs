using FluentAssertions;
using Microsoft.SemanticKernel;
using RelationshipIntelligence.AI;
using System;
using System.Net;
using System.Net.Http;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// A provider failure must tell the user what to fix: a bad key is not a
    /// rate limit, and neither is a connectivity problem.
    /// </summary>
    public class CopilotErrorClassificationTests
    {
        [Theory]
        [InlineData(401, "API key")]
        [InlineData(403, "API key")]
        [InlineData(404, "model")]
        [InlineData(408, "timed out")]
        [InlineData(429, "rate-limit")]
        [InlineData(500, "temporarily unavailable")]
        [InlineData(503, "temporarily unavailable")]
        public void ForProviderStatus_MapsToAnActionableMessage(int status, string expected)
        {
            var mapped = CopilotErrors.ForProviderStatus(status, new Exception("inner"));

            mapped.Message.Should().Contain(expected);
            mapped.InnerException.Should().NotBeNull();
        }

        [Fact]
        public void ForProviderStatus_UnknownStatus_KeepsTheStatusInTheMessage()
        {
            CopilotErrors.ForProviderStatus(499, new Exception("inner"))
                .Message.Should().Contain("499");
        }

        [Fact]
        public void FromModelFailure_HttpOperationException_UsesItsStatus()
        {
            var ex = new HttpOperationException("provider blew up")
            {
                StatusCode = HttpStatusCode.Unauthorized
            };

            CopilotErrors.FromModelFailure(ex).Message.Should().Contain("API key");
        }

        [Fact]
        public void FromModelFailure_Connectivity_StaysGeneric()
        {
            CopilotErrors.FromModelFailure(new HttpRequestException("dns"))
                .Message.Should().Contain("could not reach");
        }

        [Fact]
        public void FromModelFailure_Timeout_SaysSo()
        {
            CopilotErrors.FromModelFailure(new OperationCanceledException())
                .Message.Should().Contain("timed out");
        }
    }
}
