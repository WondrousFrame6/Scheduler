using System.Windows.Media;

namespace Scheduler.App;

public sealed class GraphBlock
{
    public double Top { get; init; }
    public double Height { get; init; }
    public double FontSize { get; init; } = 11;
    public string Text { get; init; } = "";
    public string Detail { get; init; } = "";
    public Brush Fill { get; init; } = Brushes.White;
    public Brush Stroke { get; init; } = Brushes.Transparent;
    public Brush Foreground { get; init; } = Brushes.Black;
}

public sealed class DoctorColumn
{
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public double Height { get; init; }
    public List<GraphBlock> Blocks { get; init; } = new();
}

public sealed class HourMark
{
    public double Top { get; init; }
    public string Text { get; init; } = "";
}

public sealed class DayOption
{
    public DateTime Date { get; init; }
    public string Text { get; init; } = "";
}
