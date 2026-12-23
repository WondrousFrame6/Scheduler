namespace Scheduler.Core;

public sealed class WeightOptions
{
    public double Alpha { get; init; } = 10;   // полнота обслуживания
    public double Beta  { get; init; } = 3;    // плотность графика
    public double Gamma { get; init; } = 2;    // равномерность загрузки
    public double Delta { get; init; } = 5;    // соблюдение предпочтений
}