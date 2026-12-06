using Microsoft.SemanticKernel;
using ServiceContracts;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Network graph context tools. Edges are shared context, never observed
    /// contact. Read-only.
    /// </summary>
    public sealed class NetworkTools
    {
        private readonly INetworkAnalysisService _network;

        public NetworkTools(INetworkAnalysisService network)
        {
            _network = network;
        }

        [KernelFunction, Description("Get network context for one person: neighbors, shared-context reasons, bridge flag. Edges are shared context, not observed contact. Read-only.")]
        public async Task<string> GetNetworkContextAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            var graph = await _network.GetGraphAsync();
            var node = graph.Nodes.FirstOrDefault(n => n.PersonId == id.Value);
            if (node == null)
                return ToolJson.Serialize(new ToolResults.Observation(false, "Person not present in the network graph."));
            var edges = graph.Edges.Where(e => e.From == id.Value || e.To == id.Value).ToList();
            var names = graph.Nodes.ToDictionary(n => n.PersonId, n => n.Name);
            return ToolJson.Serialize(new ToolResults.Network.Context(
                node,
                edges.Select(e => new ToolResults.Network.Neighbor(
                    e.From == id.Value ? e.To : e.From,
                    names.TryGetValue(e.From == id.Value ? e.To : e.From, out var name) ? name : "Unnamed contact",
                    e.Reason))));
        }
    }
}
