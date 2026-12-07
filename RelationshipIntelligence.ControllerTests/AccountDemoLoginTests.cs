using ContactsManager.API.Controllers;
using ContactsManger.Core.Domain.IdentityEntities;
using ContactsManger.Core.DTOs;
using ContactsManger.Core.ServiceContracts;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Moq;
using System;
using System.Threading.Tasks;
using Xunit;

namespace CRUDTests.ControllersTest
{
    /// <summary>
    /// The recruiter demo must not ship an e-mail/password pair in the client
    /// bundle. A rate-limited server endpoint issues the demo session instead,
    /// and it only works when the demo account actually exists.
    /// </summary>
    public class AccountDemoLoginTests
    {
        private static Mock<UserManager<ApplicationUser>> UserManager(ApplicationUser? user)
        {
            var manager = new Mock<UserManager<ApplicationUser>>(
                Mock.Of<IUserStore<ApplicationUser>>(),
                Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
                Mock.Of<IPasswordHasher<ApplicationUser>>(),
                new System.Collections.Generic.List<IUserValidator<ApplicationUser>>(),
                new System.Collections.Generic.List<IPasswordValidator<ApplicationUser>>(),
                Mock.Of<ILookupNormalizer>(),
                new IdentityErrorDescriber(),
                Mock.Of<IServiceProvider>(),
                Mock.Of<Microsoft.Extensions.Logging.ILogger<UserManager<ApplicationUser>>>());
            manager.Setup(m => m.FindByEmailAsync(It.IsAny<string>())).ReturnsAsync(user);
            if (user != null)
                manager.Setup(m => m.UpdateAsync(user)).ReturnsAsync(IdentityResult.Success);
            return manager;
        }

        private static AccountController Controller(
            Mock<UserManager<ApplicationUser>> users,
            Mock<IjwtAuthentication> jwt) =>
            new(users.Object, null!, null!, jwt.Object, new ConfigurationBuilder().Build());

        [Fact]
        public async Task PostDemoLogin_ExistingDemoUser_ReturnsTokens()
        {
            var user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                Email = "recruiter.demo@relationshipintel.dev",
                PersonName = "Recruiter Demo"
            };
            var users = UserManager(user);
            var jwt = new Mock<IjwtAuthentication>();
            jwt.Setup(j => j.Authenticate(user.Id, user.Email, user.PersonName))
                .Returns(new AuthentocationRespones
                {
                    token = "jwt",
                    refreshToken = "refresh",
                    personeEmail = user.Email,
                    personeName = user.PersonName
                });

            var result = await Controller(users, jwt).PostDemoLogin();

            var ok = result.Should().BeOfType<OkObjectResult>().Subject;
            ok.Value.Should().BeOfType<AuthentocationRespones>().Which.token.Should().Be("jwt");
        }

        [Fact]
        public async Task PostDemoLogin_MissingDemoUser_ReturnsNotFound()
        {
            var users = UserManager(null);

            var result = await Controller(users, new Mock<IjwtAuthentication>()).PostDemoLogin();

            result.Should().BeOfType<NotFoundObjectResult>();
        }
    }
}
