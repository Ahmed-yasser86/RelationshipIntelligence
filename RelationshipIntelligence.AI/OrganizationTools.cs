using Microsoft.SemanticKernel;
using ServiceContracts;
using System.ComponentModel;
using System.Linq;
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
                return ToolJson.Serialize(new ToolResults.Failure("Organization lookup is unavailable."));
            var orgs = await _organizations.GetAllAsync();
            return ToolJson.Serialize(new ToolResults.Organizations.Listing(
                true,
                orgs.Count,
                orgs.Select(o => new ToolResults.Organizations.Summary(o.CircleId, o.Name, o.MemberCount))));
        }
    }
}
