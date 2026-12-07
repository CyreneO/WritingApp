using System.Windows.Controls;

namespace LocalWriter;

internal sealed record TagChoices(string? Name)
{
    public override string ToString() => Name ?? "全部标签";

    internal static string? Bind(ComboBox box, IEnumerable<string> names, string? selected)
    {
        var choices = names.Select(name => new TagChoices(name)).Prepend(new TagChoices((string?)null)).ToArray();
        var choice = choices.FirstOrDefault(item => item.Name == selected) ?? choices[0];
        box.ItemsSource = choices;
        box.SelectedItem = choice;
        return choice.Name;
    }
}
