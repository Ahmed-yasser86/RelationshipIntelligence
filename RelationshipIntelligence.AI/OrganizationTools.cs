using Microsoft.SemanticKernel;
using ServiceContracts;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Organization listing tools. Read-only.
    /// </summary>
    public sealed class OrganizationTools
    {
        private readonly IOrganizationService? _organizations;

        public OrganizationTools(IOrganizationService? organizations = null)
        {
            _organizations = organizations;
        }

        [KernelFunction, Description("List all organizations with member counts. Use for 'what companies / which orgs do I have' questions. Read-only.")]
        public async Task<string> ListOrganizationsAsync()
        {
            if (_organizations == null)
                return JsonSerializer.Serialize(new { error = "Organization lookup is unavailable." }, ToolJson.Options);
            var orgs = await _organizations.GetAllAsync();
            return JsonSerializer.Serialize(new
            {
                observed = true,
                count = orgs.Count,
                organizations = orgs.Select(o => new { o.CircleId, o.Name, o.MemberCount })
            }, ToolJson.Options);
        }
    }
}
