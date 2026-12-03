using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// A right triangle filling the element's top right half (USS has no shapes). Its colour is the USS custom
    /// property <c>--corner-color</c>, so a class picks it; a crate's corner shows its question's exam domain.
    /// </summary>
    [UxmlElement]
    public partial class CornerTriangle : VisualElement
    {
        static readonly CustomStyleProperty<Color> ColorProperty = new("--corner-color");

        Color _color = Color.clear;

        public CornerTriangle()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += OnGenerateVisualContent;
            RegisterCallback<CustomStyleResolvedEvent>(OnCustomStyleResolved);
        }

        void OnCustomStyleResolved(CustomStyleResolvedEvent evt)
        {
            var color = evt.customStyle.TryGetValue(ColorProperty, out var value) ? value : Color.clear;
            if (color == _color)
                return;
            _color = color;
            MarkDirtyRepaint();
        }

        void OnGenerateVisualContent(MeshGenerationContext context)
        {
            var rect = contentRect;
            if (_color.a <= 0f || rect.width <= 0f || rect.height <= 0f)
                return;
            var painter = context.painter2D;
            painter.fillColor = _color;
            painter.BeginPath();
            painter.MoveTo(new Vector2(rect.xMin, rect.yMin));
            painter.LineTo(new Vector2(rect.xMax, rect.yMin));
            painter.LineTo(new Vector2(rect.xMax, rect.yMax));
            painter.ClosePath();
            painter.Fill();
        }
    }
}
