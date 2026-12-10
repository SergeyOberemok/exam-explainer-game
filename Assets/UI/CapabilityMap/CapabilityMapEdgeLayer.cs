using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// Draws the capability map's branches with Painter2D, under its boxes: one curve per link of
    /// <see cref="RadialMapLayout"/>, thicker towards the root. The colours come from USS custom properties on
    /// <c>.capmap__edges</c>, so the palette stays in <c>PickOne.uss</c>.
    /// </summary>
    sealed class CapabilityMapEdgeLayer : VisualElement
    {
        static readonly CustomStyleProperty<Color> DomainColorProperty = new("--capmap-edge-domain-color");
        static readonly CustomStyleProperty<Color> EdgeColorProperty = new("--capmap-edge-color");

        readonly List<RadialMapEdge> _edges = new();
        Color _domainColor = new(0.659f, 0.196f, 0.137f);
        Color _edgeColor = new(0.165f, 0.09f, 0.059f, 0.55f);

        public CapabilityMapEdgeLayer()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("capmap__edges");
            generateVisualContent += OnGenerateVisualContent;
            RegisterCallback<CustomStyleResolvedEvent>(OnCustomStyleResolved);
        }

        public void SetEdges(IEnumerable<RadialMapEdge> edges)
        {
            _edges.Clear();
            if (edges != null)
                _edges.AddRange(edges);
            MarkDirtyRepaint();
        }

        void OnCustomStyleResolved(CustomStyleResolvedEvent evt)
        {
            if (evt.customStyle.TryGetValue(DomainColorProperty, out var domain))
                _domainColor = domain;
            if (evt.customStyle.TryGetValue(EdgeColorProperty, out var edge))
                _edgeColor = edge;
            MarkDirtyRepaint();
        }

        void OnGenerateVisualContent(MeshGenerationContext context)
        {
            var painter = context.painter2D;
            painter.lineJoin = LineJoin.Round;
            painter.lineCap = LineCap.Round;
            foreach (var edge in _edges)
            {
                painter.strokeColor = edge.Kind == RadialEdgeKind.Domain ? _domainColor : _edgeColor;
                painter.lineWidth = edge.Kind switch
                {
                    RadialEdgeKind.Domain => 4f,
                    RadialEdgeKind.Capability => 2.5f,
                    _ => 1.5f,
                };
                painter.BeginPath();
                painter.MoveTo(ToVector(edge.Start));
                painter.BezierCurveTo(ToVector(edge.Control1), ToVector(edge.Control2), ToVector(edge.End));
                painter.Stroke();
            }
        }

        static Vector2 ToVector(FlowPoint point) => new(point.X, point.Y);
    }
}
