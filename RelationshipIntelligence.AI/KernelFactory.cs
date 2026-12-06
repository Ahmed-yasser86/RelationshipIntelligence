using Microsoft.Extensions.DependencyInjection;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using ServiceContracts;
using System;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Builds a kernel for one request. An interface so tests can supply a
    /// scripted chat service without a live provider.
    /// </summary>
    public interface IKernelFactory
    {
        Task<Kernel> CreateAsync(RelationshipPlugin? plugin = null);
    }

    /// <summary>
    /// Builds a Semantic Kernel instance from the current user's provider settings.
    /// One OpenAI-compatible connector covers OpenAI, Gemini, and custom endpoints:
    /// only the base URL, model, and key differ.
    /// </summary>
    public sealed class KernelFactory : IKernelFactory
    {
        private readonly IAiProviderSettingsService _settingsService;
        private readonly string? _fallbackModel;

        public KernelFactory(IAiProviderSettingsService settingsService, string? fallbackModel = null)
        {
            _settingsService = settingsService;
            _fallbackModel = fallbackModel;
        }

        public async Task<Kernel> CreateAsync(RelationshipPlugin? plugin = null)
        {
            var settings = await _settingsService.GetAsync();
            var apiKey = await _settingsService.GetUnprotectedKeyAsync();

            if (string.IsNullOrWhiteSpace(settings.Model) || string.IsNullOrWhiteSpace(apiKey))
                throw new CopilotNotConfiguredException();

            var endpoint = string.IsNullOrWhiteSpace(settings.BaseUrl)
                ? "https://api.openai.com/v1"
                : settings.BaseUrl.Trim().TrimEnd('/');

            var builder = Kernel.CreateBuilder();
#pragma warning disable SKEXP0010 // The connector constructor is experimental, exactly like AddOpenAIChatCompletion.
            var primary = new OpenAIChatCompletionService(settings.Model.Trim(), new Uri(endpoint), apiKey);
            IChatCompletionService chat = string.IsNullOrWhiteSpace(_fallbackModel)
                || string.Equals(_fallbackModel.Trim(), settings.Model.Trim(), StringComparison.OrdinalIgnoreCase)
                    ? primary
                    : new FallbackChatCompletionService(
                        primary,
                        new OpenAIChatCompletionService(_fallbackModel.Trim(), new Uri(endpoint), apiKey));
#pragma warning restore SKEXP0010
            builder.Services.AddSingleton(chat);

            var kernel = builder.Build();
            if (plugin != null)
                kernel.Plugins.AddFromObject(plugin, "relationships");

            return kernel;
        }
    }
}
