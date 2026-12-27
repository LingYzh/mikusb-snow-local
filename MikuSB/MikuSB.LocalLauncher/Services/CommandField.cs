using System.ComponentModel;

namespace MikuSB.LocalLauncher.Services;

internal sealed class CommandField(string id, string label, string value, Action edited,
    int min = 0, int max = 0, bool pick = false) : INotifyPropertyChanged
{
    private int _limit = max;
    private string _value = value;
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Id => id;
    public string Label => label;
    public override string ToString() => Label;
    public string Value
    {
        get => _value;
        set
        {
            if (value == _value) return;
            _value = value;
            PropertyChanged?.Invoke(this, new(nameof(Value)));
            PropertyChanged?.Invoke(this, new(nameof(Display)));
            edited();
        }
    }
    public string Display => Value.Length == 0 ? "点击选择" : Value;
    public bool IsPick => pick;
    public bool IsNumber => _limit > 0;
    public bool IsText => !IsPick && !IsNumber;
    public string Pick => "pick:" + id;
    public string Plus => "plus:" + id;
    public string Minus => "minus:" + id;
    public string Maximum => "max:" + id;
    public string Error => IsNumber && (!int.TryParse(Value, out var n) || n < min || n > _limit)
        ? $"{Label}范围为 {min} 到 {_limit}。" : "";

    public void SetLimit(int value)
    {
        _limit = value;
        if (int.TryParse(Value, out var n) && n > value) Value = value.ToString();
    }

    public void Step(string action)
    {
        var current = int.TryParse(Value, out var number) ? Math.Clamp(number, min, _limit) : min;
        Value = (action == "max" ? _limit : Math.Clamp(current + (action == "plus" ? 1 : -1), min, _limit)).ToString();
    }
}
