using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;

namespace ElexonConsole.Gui;

/// <summary>Restyles the Fluent controls (buttons, toggles, inputs, spinners, drop-downs, check boxes, tool tips) to the app's flat dark look: panel-coloured fills,
/// 1 px borders, 4 px corners, one control height, cyan accent and focus, body-size text. Done through Fluent's own resource keys so hover, pressed and focus states keep working.</summary>
public static class AppStyles
{
    public static void Apply(Application app)
    {
        var r = app.Resources;
        void B(string key, IBrush b) => r[key] = b;
        // buttons (also the spinner and toggle buttons)
        foreach (var p in new[] { "Button", "RepeatButton", "ToggleButton" })
        {
            B(p + "Background", Pal.PanelHi); B(p + "BackgroundPointerOver", Pal.Hover); B(p + "BackgroundPressed", Pal.Border); B(p + "BackgroundDisabled", Pal.Panel);
            B(p + "Foreground", Pal.Text); B(p + "ForegroundPointerOver", Pal.Text); B(p + "ForegroundPressed", Pal.Text); B(p + "ForegroundDisabled", Pal.Muted);
            B(p + "BorderBrush", Pal.Border); B(p + "BorderBrushPointerOver", Pal.Accent); B(p + "BorderBrushPressed", Pal.Accent); B(p + "BorderBrushDisabled", Pal.Border);
        }
        B("ToggleButtonBackgroundChecked", Pal.Accent); B("ToggleButtonBackgroundCheckedPointerOver", Pal.Accent); B("ToggleButtonBackgroundCheckedPressed", Pal.Accent);
        B("ToggleButtonForegroundChecked", Pal.Bg); B("ToggleButtonForegroundCheckedPointerOver", Pal.Bg); B("ToggleButtonForegroundCheckedPressed", Pal.Bg);
        B("ToggleButtonBorderBrushChecked", Pal.Accent); B("ToggleButtonBorderBrushCheckedPointerOver", Pal.Text);
        // text inputs (TextBox, NumericUpDown, the find box)
        B("TextControlBackground", Pal.Bg); B("TextControlBackgroundPointerOver", Pal.Bg); B("TextControlBackgroundFocused", Pal.Bg); B("TextControlBackgroundDisabled", Pal.Panel);
        B("TextControlBorderBrush", Pal.Border); B("TextControlBorderBrushPointerOver", Pal.Muted); B("TextControlBorderBrushFocused", Pal.Accent);
        B("TextControlForeground", Pal.Text); B("TextControlForegroundPointerOver", Pal.Text); B("TextControlForegroundFocused", Pal.Text);
        B("TextControlPlaceholderForeground", Pal.Muted); B("TextControlPlaceholderForegroundPointerOver", Pal.Muted); B("TextControlPlaceholderForegroundFocused", Pal.Muted);
        B("TextControlSelectionHighlightColor", Pal.Accent);
        r["TextControlThemeMinHeight"] = Sp.Ctl; r["TextControlThemePadding"] = new Thickness(8, 3, 8, 3); r["TextControlBorderThemeThickness"] = new Thickness(1); r["TextControlBorderThemeThicknessFocused"] = new Thickness(1);
        // drop-downs
        B("ComboBoxBackground", Pal.Bg); B("ComboBoxBackgroundPointerOver", Pal.Bg); B("ComboBoxBackgroundPressed", Pal.Bg); B("ComboBoxBorderBrush", Pal.Border); B("ComboBoxBorderBrushPointerOver", Pal.Muted); B("ComboBoxBorderBrushPressed", Pal.Accent);
        B("ComboBoxForeground", Pal.Text); B("ComboBoxDropDownBackground", Pal.PanelHi); B("ComboBoxDropDownBorderBrush", Pal.Border); B("ComboBoxDropDownGlyphForeground", Pal.Muted);
        r["ComboBoxMinHeight"] = Sp.Ctl;
        // check boxes: the accent is cyan through the palette; the box and its text
        B("CheckBoxForegroundUnchecked", Pal.Text); B("CheckBoxForegroundChecked", Pal.Text); B("CheckBoxForegroundUncheckedPointerOver", Pal.Text); B("CheckBoxForegroundCheckedPointerOver", Pal.Text);
        B("CheckBoxCheckBackgroundStrokeUnchecked", Pal.Muted); B("CheckBoxCheckBackgroundStrokeUncheckedPointerOver", Pal.Accent); B("CheckBoxCheckBackgroundFillUnchecked", Pal.Bg);
        B("CheckBoxCheckGlyphForegroundChecked", Pal.Bg); B("CheckBoxCheckGlyphForegroundCheckedPointerOver", Pal.Bg);
        // tool tips and flyouts
        B("ToolTipBackground", Pal.PanelHi); B("ToolTipForeground", Pal.Text); B("ToolTipBorderBrush", Pal.Border);
        r["ToolTipContentThemeFontSize"] = Ty.Caption; r["ControlContentThemeFontSize"] = Ty.Body; r["ContentControlThemeFontFamily"] = Pal.UiFont;
        B("FlyoutPresenterBackground", Pal.PanelHi); B("FlyoutBorderThemeBrush", Pal.Border);

        // sizes and shapes
        var pad = new Thickness(12, 3); var corner = Sp.Control;
        void Common<T>() where T : Control => app.Styles.Add(new Style(x => x.OfType<T>())
        {
            Setters = { new Setter(TemplatedControl.FontSizeProperty, Ty.Body), new Setter(TemplatedControl.CornerRadiusProperty, corner), new Setter(Avalonia.Layout.Layoutable.MinHeightProperty, Sp.Ctl),
                new Setter(Avalonia.Layout.Layoutable.VerticalAlignmentProperty, Avalonia.Layout.VerticalAlignment.Center) }
        });
        Common<Button>(); Common<ToggleButton>(); Common<TextBox>(); Common<NumericUpDown>(); Common<ComboBox>(); Common<CheckBox>();
        foreach (var t in new[] { typeof(Button), typeof(ToggleButton) })
            app.Styles.Add(new Style(x => x.OfType(t)) { Setters = { new Setter(TemplatedControl.PaddingProperty, pad), new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold), new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)) } });
        app.Styles.Add(new Style(x => x.OfType<ComboBox>()) { Setters = { new Setter(TemplatedControl.PaddingProperty, new Thickness(8, 2, 8, 2)) } });
        app.Styles.Add(new Style(x => x.OfType<TextBlock>()) { Setters = { new Setter(TextBlock.FontFamilyProperty, Pal.UiFont) } });
    }
}
