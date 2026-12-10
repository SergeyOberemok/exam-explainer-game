using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// Draws the capability map's layers (<see cref="CapabilityMapLayers"/>) with Painter2D over the branches and under
    /// the boxes: relations as arcs with an arrowhead at the domain that builds on the other, shared questions as dashed
    /// chords. Each link's label is an absolute <see cref="Label"/> centred on its midpoint. The colours are USS custom
    /// properties on <c>.capmap__layers</c>.
    /// </summary>
    sealed class CapabilityMapLayerOverlay : VisualElement
    {
        static readonly CustomStyleProperty<Color> RelationColorProperty = new("--capmap-relation-color");
        static readonly CustomStyleProperty<Color> SharedColorProperty = new("--capmap-shared-color");

        readonly List<MapLink> _links = new();
        Color _relationColor = new(0.196f, 0.396f, 0.337f, 0.85f);
        Color _sharedColor = new(0.659f, 0.196f, 0.137f, 0.8f);

        public CapabilityMapLayerOverlay()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("capmap__layers");
            generateVisualContent += OnGenerateVisualContent;
            RegisterCallback<CustomStyleResolvedEvent>(OnCustomStyleResolved);
        }

        public void SetLinks(IEnumerable<MapLink> links)
        {
            _links.Clear();
            if (links != null)
                _links.AddRange(links);
            // The labels are data-driven positions, like the flow map's edge labels.
            Clear();
            foreach (var link in _links)
            {
                if (string.IsNullOrEmpty(link.Label))
                    continue;
                var label = new Label(link.Label) { enableRichText = false, pickingMode = PickingMode.Ignore };
                label.AddToClassList("capmap__layer-label");
                label.AddToClassList(link.Kind == MapLinkKind.Relation
                    ? "capmap__layer-label--relation"
                    : "capmap__layer-label--shared");
                label.style.left = link.LabelAt.X;
                label.style.top = link.LabelAt.Y;
                Add(label);
            }
            MarkDirtyRepaint();
        }

        void OnCustomStyleResolved(CustomStyleResolvedEvent evt)
        {
            if (evt.customStyle.TryGetValue(RelationColorProperty, out var relation))
                _relationColor = relation;
            if (evt.customStyle.TryGetValue(SharedColorProperty, out var shared))
                _sharedColor = shared;
            MarkDirtyRepaint();
        }

        void OnGenerateVisualContent(MeshGenerationContext context)
        {
            var painter = context.painter2D;
            painter.lineJoin = LineJoin.Round;
            painter.lineCap = LineCap.Round;
            foreach (var link in _links)
            {
                var relation = link.Kind == MapLinkKind.Relation;
                var color = relation ? _relationColor : _sharedColor;
                painter.strokeColor = color;
                painter.lineWidth = relation ? 2.5f : 2f;
                if (!relation)
                    painter.SetDashPattern(6f, 5f);
                painter.BeginPath();
                painter.MoveTo(ToVector(link.Start));
                painter.BezierCurveTo(ToVector(link.Control1), ToVector(link.Control2), ToVector(link.End));
                painter.Stroke();
                painter.SetDashPattern(ReadOnlySpan<float>.Empty);
                if (!link.HasArrow)
                    continue;
                painter.fillColor = color;
                painter.BeginPath();
                painter.MoveTo(ToVector(link.End));
                painter.LineTo(ToVector(link.ArrowLeft));
                painter.LineTo(ToVector(link.ArrowRight));
                painter.ClosePath();
                painter.Fill();
            }
        }

        static Vector2 ToVector(FlowPoint point) => new(point.X, point.Y);
    }
}
