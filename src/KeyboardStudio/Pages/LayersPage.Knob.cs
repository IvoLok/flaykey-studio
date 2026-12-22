using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KeyboardStudio.Services.Layers;

namespace KeyboardStudio.Pages;

public partial class LayersPage
{
    // ------------------------------------------------------------ the volume knob on this layer

    /// <summary>The shown layer's knob job: a list of jobs (the volume first), and the program for an app's volume.</summary>
    private void BuildKnob()
    {
        KnobEditor.Children.Clear();
        string name = S.LayerName(_layer);
        KnobTitle.Text = _layer == 0 ? "The knob" : $"The knob on {name}";
        string? spec = S.Layers[_layer].Knob;
        var job = Knob.Find(spec);
        KnobHint.Text = _layer == 0
            ? "What turning and pressing the volume knob does when no layer is on. Fn + knob still switches it to the screen menu."
            : $"What turning and pressing the volume knob does while {name} is on.";

        var box = new ComboBox { Margin = new Thickness(0, 0, 0, 4) };
        System.Windows.Automation.AutomationProperties.SetName(box, "Knob job");
        string usual = _layer == 0 ? "Volume (as usual)" : S.Layers[0].Knob is { } normal ? $"Same as Normal ({Knob.Find(normal)?.Name})" : "Volume (as usual)";
        box.Items.Add(new ComboBoxItem { Content = usual, Tag = "" });
        foreach (var j in Knob.Jobs) box.Items.Add(new ComboBoxItem { Content = j.Name, Tag = j.Id });
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == (job?.Id ?? ""));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is not ComboBoxItem { Tag: string id }) return;
            S.Layers[_layer].Knob = id.Length == 0 ? null
                : Knob.Jobs.First(j => j.Id == id).NeedsApp ? $"{id}:{(job?.NeedsApp == true ? Services.AppActions.Parse(spec!).Setting : null) ?? "discord"}"
                : id;
            Changed();
            BuildKnob();
        };
        KnobEditor.Children.Add(box);

        if (job?.NeedsApp == true)
        {
            int layer = _layer;
            var app = new TextBox { Text = Services.AppActions.Parse(spec!).Setting ?? "", Margin = new Thickness(0, 0, 0, 4) };
            System.Windows.Automation.AutomationProperties.SetName(app, "Knob program name");
            void Save()
            {
                // Only into the layer and job this box was made for (it saves when it loses focus, maybe after a switch).
                if (_layer != layer || Knob.Find(S.Layers[layer].Knob)?.NeedsApp != true) return;
                string typed = Services.AutoSwitcher.NormalizeApp(app.Text);
                if (typed.Length == 0 || S.Layers[layer].Knob == $"app:{typed}") return;
                S.Layers[layer].Knob = $"app:{typed}";
                Changed();
            }
            app.LostFocus += (_, _) => Save();
            app.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
            KnobEditor.Children.Add(app);
            KnobEditor.Children.Add(Hint("The program's name, like discord, wow or spotify (Task Manager → Details, without .exe)."));
        }
        if (job is not null)
            KnobEditor.Children.Add(Hint(job.Moves + " Layers must be on (Use layers at the top)."));
    }
}
