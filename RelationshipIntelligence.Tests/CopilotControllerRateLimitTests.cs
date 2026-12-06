using ContactsManager.API.Controllers;
using FluentAssertions;
using Microsoft.AspNetCore.RateLimiting;
using System.Linq;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// The "Ai" limiter is configured in Program.cs; it only applies when a
    /// controller actually asks for it. The co-pilot spends model tokens, so it
    /// is the endpoint that must be limited.
    /// </summary>
    public class CopilotControllerRateLimitTests
    {
        [Fact]
        public void CopilotController_UsesTheAiRateLimitPolicy()
        {
            var attribute = typeof(CopilotController)
                .GetCustomAttributes(typeof(EnableRateLimitingAttribute), inherit: true)
                .Cast<EnableRateLimitingAttribute>()
                .Should()
                .ContainSingle()
                .Subject;

            attribute.PolicyName.Should().Be("Ai");
        }
    }
}
