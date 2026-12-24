using System;
using System.Collections.Generic;
using System.Linq;

namespace ExamCards.Exam.Api
{
    /// <summary>The question's map and each answer's steps.</summary>
    public static partial class GameQuestionMapper
    {
        /// <summary>
        /// Drops nodes without a unique id or a known type, and edges that don't join two kept nodes or have an
        /// unknown type. An unknown status counts as <see cref="FlowStatus.Unknown"/>.
        /// </summary>
        static DecisionFlow ToFlow(GameFlowDto dto, HashSet<string> refs)
        {
            if (dto?.nodes == null || dto.nodes.Length == 0)
                return DecisionFlow.Empty;

            var nodes = new List<FlowNode>();
            var ids = new HashSet<string>();
            foreach (var node in dto.nodes)
            {
                var id = node?.id?.Trim();
                if (string.IsNullOrEmpty(id) || !TryParseNodeType(node.type, out var type) || !ids.Add(id))
                    continue;
                nodes.Add(new FlowNode
                {
                    Id = id,
                    Type = type,
                    Label = node.label?.Trim() ?? string.Empty,
                    EntityRefs = refs == null ? CleanList(node.entity_ids) : KnownRefs(node.entity_ids, refs),
                    Icon = EntityIconResolver.CleanKey(node.icon),
                    ConditionId = node.condition_id?.Trim() ?? string.Empty,
                    Status = ToStatus(node.source_status),
                    IsQuestion = node.is_question,
                    Added = node.added,
                });
            }
            if (nodes.Count == 0)
                return DecisionFlow.Empty;

            var edges = new List<FlowEdge>();
            foreach (var edge in dto.edges ?? Array.Empty<FlowEdgeDto>())
            {
                var source = edge?.source?.Trim();
                var target = edge?.target?.Trim();
                if (source == null || target == null || !ids.Contains(source) || !ids.Contains(target)
                    || !TryParseEdgeType(edge.type, out var type))
                    continue;
                edges.Add(new FlowEdge
                {
                    Source = source,
                    Target = target,
                    Type = type,
                    Label = edge.label?.Trim() ?? string.Empty,
                    Status = ToStatus(edge.source_status),
                    Added = edge.added,
                });
            }

            return new DecisionFlow
            {
                Primary = dto.primary?.Trim() ?? string.Empty,
                Secondary = CleanList(dto.secondary),
                Reason = dto.reason?.Trim() ?? string.Empty,
                Trigger = dto.trigger?.Trim() ?? string.Empty,
                Nodes = nodes,
                Edges = edges,
            };
        }

        static bool TryParseNodeType(string value, out FlowNodeType type)
        {
            switch (value)
            {
                case "start": type = FlowNodeType.Start; return true;
                case "process": type = FlowNodeType.Process; return true;
                case "decision": type = FlowNodeType.Decision; return true;
                case "input": type = FlowNodeType.Input; return true;
                case "output": type = FlowNodeType.Output; return true;
                case "human_review": type = FlowNodeType.HumanReview; return true;
                case "end": type = FlowNodeType.End; return true;
                default: type = default; return false;
            }
        }

        static bool TryParseEdgeType(string value, out FlowEdgeType type)
        {
            switch (value)
            {
                case "next": type = FlowEdgeType.Next; return true;
                case "yes": type = FlowEdgeType.Yes; return true;
                case "no": type = FlowEdgeType.No; return true;
                case "unknown": type = FlowEdgeType.Unknown; return true;
                case "approved": type = FlowEdgeType.Approved; return true;
                case "rejected": type = FlowEdgeType.Rejected; return true;
                case "custom": type = FlowEdgeType.Custom; return true;
                default: type = default; return false;
            }
        }

        static FlowStatus ToStatus(string value) =>
            value == "explicit" ? FlowStatus.Explicit
            : value == "inferred" ? FlowStatus.Inferred
            : FlowStatus.Unknown;
    }
}
