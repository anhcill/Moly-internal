using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace InternalManagement.Desktop.Services;

public sealed record PromptOption(string Value, string Label);

public enum PromptFieldKind
{
    Text,
    Date,
    Time
}

public sealed record PromptField(
    string Key,
    string Label,
    string? InitialValue = null,
    bool IsRequired = true,
    IReadOnlyList<PromptOption>? Options = null,
    bool IsMultiline = false,
    PromptFieldKind Kind = PromptFieldKind.Text,
    string? OptionsDependOnKey = null,
    Func<string, IReadOnlyList<PromptOption>>? OptionsFactory = null,
    string? RequiredWhenKey = null,
    string? RequiredWhenValue = null,
    string? ValueDependOnKey = null,
    Func<string, string>? ValueFactory = null);

public static class PromptDialog
{
    public static bool TryShow(
        Window owner,
        string title,
        IReadOnlyList<PromptField> fields,
        out IReadOnlyDictionary<string, string> values)
    {
        var controls = new Dictionary<string, Control>();
        IReadOnlyDictionary<string, string> submittedValues = new Dictionary<string, string>();
        var dialog = new Window
        {
            Owner = owner,
            Title = title,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = fields.Count >= 6 ? 780 : 540,
            MinWidth = fields.Count >= 6 ? 680 : 460,
            Height = Math.Min(fields.Count >= 6 ? 640 : Math.Max(340, 190 + fields.Count * 72), Math.Max(460, SystemParameters.WorkArea.Height - 40)),
            MaxHeight = Math.Max(520, SystemParameters.WorkArea.Height - 36),
            ResizeMode = ResizeMode.CanResizeWithGrip,
            ShowInTaskbar = false
        };

        var isTwoColumn = fields.Count >= 6;
        var fieldsGrid = new Grid();
        fieldsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (isTwoColumn)
        {
            fieldsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            fieldsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        var fieldColumns = isTwoColumn ? 2 : 1;
        var fieldRows = (int)Math.Ceiling(fields.Count / (double)fieldColumns);
        for (var row = 0; row < fieldRows; row++)
            fieldsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (var fieldIndex = 0; fieldIndex < fields.Count; fieldIndex++)
        {
            var field = fields[fieldIndex];
            var fieldPanel = new StackPanel();
            fieldPanel.Children.Add(new TextBlock
            {
                Text = field.IsRequired ? $"{field.Label} *" : field.Label,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)Application.Current.TryFindResource("TextMutedBrush") ?? Brushes.Gray,
                Margin = new Thickness(0, 0, 0, 4)
            });

            Control control;
            if (field.Kind == PromptFieldKind.Date)
            {
                var datePicker = new DatePicker
                {
                    Height = 34,
                    Padding = new Thickness(8, 3, 8, 3),
                    Margin = new Thickness(0, 0, 0, 9),
                    SelectedDateFormat = DatePickerFormat.Short,
                    Language = System.Windows.Markup.XmlLanguage.GetLanguage("vi-VN"),
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                datePicker.DateValidationError += (_, args) =>
                {
                    var text = args.Text?.Trim();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        var formats = new[] { "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy", "d-M-yyyy" };
                        if (DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d1))
                        {
                            datePicker.SelectedDate = d1;
                            args.ThrowException = false;
                            return;
                        }

                        if (DateTime.TryParse(text, new CultureInfo("vi-VN"), DateTimeStyles.None, out var d2) ||
                            DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out d2) ||
                            DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out d2))
                        {
                            datePicker.SelectedDate = d2;
                            args.ThrowException = false;
                        }
                    }
                };
                if (DateTime.TryParseExact(field.InitialValue, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var initialDate))
                {
                    datePicker.SelectedDate = initialDate;
                }
                datePicker.CalendarClosed += (_, _) =>
                {
                    if (System.Windows.Input.Mouse.Captured is System.Windows.Controls.Primitives.CalendarItem
                        or System.Windows.Controls.Calendar)
                    {
                        System.Windows.Input.Mouse.Capture(null);
                    }
                };
                control = datePicker;
            }
            else if (field.Kind == PromptFieldKind.Time)
            {
                var timeOptions = BuildTimeOptions(field.InitialValue);
                var combo = new ComboBox
                {
                    Height = 34,
                    Padding = new Thickness(8, 5, 8, 5),
                    ItemsSource = timeOptions,
                    DisplayMemberPath = nameof(PromptOption.Label),
                    SelectedValuePath = nameof(PromptOption.Value),
                    SelectedIndex = 0,
                    Margin = new Thickness(0, 0, 0, 9)
                };
                if (!string.IsNullOrWhiteSpace(field.InitialValue))
                {
                    combo.SelectedValue = field.InitialValue;
                }
                control = combo;
            }
            else if (field.Options is { Count: > 0 } || field.OptionsFactory is not null)
            {
                var combo = new ComboBox
                {
                    Height = 34,
                    Padding = new Thickness(8, 5, 8, 5),
                    ItemsSource = field.Options ?? Array.Empty<PromptOption>(),
                    DisplayMemberPath = nameof(PromptOption.Label),
                    SelectedValuePath = nameof(PromptOption.Value),
                    SelectedIndex = 0,
                    Margin = new Thickness(0, 0, 0, 9)
                };
                if (!string.IsNullOrWhiteSpace(field.InitialValue))
                {
                    combo.SelectedValue = field.InitialValue;
                }
                control = combo;
            }
            else
            {
                var isMoney = IsMoneyField(field);
                var initial = field.InitialValue ?? string.Empty;
                if (isMoney && TryParseVnd(initial, decimal.MinValue, decimal.MaxValue, out var initNum))
                {
                    initial = string.Format(ViCulture, "{0:N0}", Math.Round(initNum, 0, MidpointRounding.AwayFromZero));
                }

                var textBox = new TextBox
                {
                    Text = initial,
                    Height = field.IsMultiline ? 78 : 34,
                    Padding = new Thickness(8, 5, 8, 5),
                    Margin = new Thickness(0, 0, 0, 9),
                    Style = Application.Current.TryFindResource("ModernTextBox") as Style,
                    AcceptsReturn = field.IsMultiline,
                    TextWrapping = field.IsMultiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    VerticalScrollBarVisibility = field.IsMultiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden
                };

                if (isMoney && !field.IsMultiline)
                {
                    textBox.TextAlignment = TextAlignment.Right;
                    textBox.ToolTip = "Định dạng tiền tệ tự động 000.000 VNĐ";
                    AttachCurrencyFormatting(textBox);
                }

                control = textBox;
            }

            controls[field.Key] = control;
            fieldPanel.Children.Add(control);
            Grid.SetColumn(fieldPanel, fieldColumns == 1 ? 0 : fieldIndex % 2 == 0 ? 0 : 2);
            Grid.SetRow(fieldPanel, fieldColumns == 1 ? fieldIndex : fieldIndex / 2);
            fieldsGrid.Children.Add(fieldPanel);
        }

        foreach (var field in fields.Where(item => item.OptionsFactory is not null))
        {
            if (controls[field.Key] is not ComboBox targetCombo ||
                string.IsNullOrWhiteSpace(field.OptionsDependOnKey) ||
                !controls.TryGetValue(field.OptionsDependOnKey, out var dependencyControl))
            {
                continue;
            }

            var dependencyField = fields.FirstOrDefault(item => item.Key == field.OptionsDependOnKey);
            if (dependencyField is null) continue;

            void RefreshOptions()
            {
                var previousValue = targetCombo.SelectedValue as string;
                var dependencyValue = ReadControlValue(dependencyField, dependencyControl);
                var options = field.OptionsFactory!(dependencyValue);
                targetCombo.ItemsSource = options;

                var preferredValue = !string.IsNullOrWhiteSpace(previousValue)
                    ? previousValue
                    : field.InitialValue;
                if (!string.IsNullOrWhiteSpace(preferredValue) &&
                    options.Any(option => option.Value == preferredValue))
                {
                    targetCombo.SelectedValue = preferredValue;
                }
                else
                {
                    targetCombo.SelectedIndex = options.Count > 0 ? 0 : -1;
                }
            }

            if (dependencyControl is ComboBox dependencyCombo)
            {
                dependencyCombo.SelectionChanged += (_, _) => RefreshOptions();
            }

            RefreshOptions();
        }

        foreach (var field in fields.Where(item => item.ValueFactory is not null))
        {
            if (controls[field.Key] is not TextBox targetTextBox ||
                string.IsNullOrWhiteSpace(field.ValueDependOnKey) ||
                !controls.TryGetValue(field.ValueDependOnKey, out var dependencyControl))
            {
                continue;
            }

            var dependencyField = fields.FirstOrDefault(item => item.Key == field.ValueDependOnKey);
            if (dependencyField is null) continue;

            void RefreshTextValue()
            {
                var dependencyValue = ReadControlValue(dependencyField, dependencyControl);
                var rawValue = field.ValueFactory!(dependencyValue) ?? string.Empty;
                if (IsMoneyField(field) && !field.IsMultiline &&
                    TryParseVnd(rawValue, decimal.MinValue, decimal.MaxValue, out var numericValue))
                {
                    targetTextBox.Text = string.Format(ViCulture, "{0:N0}", Math.Round(numericValue, 0, MidpointRounding.AwayFromZero));
                }
                else
                {
                    targetTextBox.Text = rawValue;
                }
            }

            if (dependencyControl is ComboBox dependencyCombo)
            {
                dependencyCombo.SelectionChanged += (_, _) => RefreshTextValue();
            }

            RefreshTextValue();
        }

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var cancelButton = new Button
        {
            Content = "Hủy",
            Width = 96,
            Height = 36,
            Margin = new Thickness(0, 0, 8, 0),
            IsCancel = true,
            Style = Application.Current.TryFindResource("OutlineButton") as Style
        };
        cancelButton.Click += (_, _) => dialog.DialogResult = false;

        var saveButton = new Button
        {
            Content = "Lưu dữ liệu",
            Width = 128,
            Height = 36,
            IsDefault = true,
            Style = Application.Current.TryFindResource("PrimaryGradientButton") as Style
        };
        var isSubmitting = false;
        saveButton.PreviewMouseLeftButtonDown += (_, _) =>
        {
            foreach (var ctrl in controls.Values)
            {
                if (ctrl is ComboBox cb && cb.IsDropDownOpen) cb.IsDropDownOpen = false;
                else if (ctrl is DatePicker dp && dp.IsDropDownOpen) dp.IsDropDownOpen = false;
            }
            saveButton.Focus();
        };
        saveButton.Click += (_, _) =>
        {
            if (isSubmitting) return;
            isSubmitting = true;
            saveButton.Focus();

            var result = new Dictionary<string, string>();
            foreach (var field in fields)
            {
                var value = ReadControlValue(field, controls[field.Key]);

                if (IsFieldRequired(field, result) && string.IsNullOrWhiteSpace(value))
                {
                    isSubmitting = false;
                    MessageBox.Show(dialog, $"Vui lòng nhập {field.Label.ToLowerInvariant()}.", "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Warning);
                    controls[field.Key].Focus();
                    return;
                }

                result[field.Key] = value;
            }

            submittedValues = result;
            dialog.DialogResult = true;
        };

        buttons.Children.Add(cancelButton);
        buttons.Children.Add(saveButton);
        DialogChrome.BuildModalShell(
            dialog,
            title,
            "Các trường có dấu (*) là bắt buộc.",
            "\uE70F",
            fieldsGrid,
            buttons);

        var accepted = dialog.ShowDialog() == true;
        values = submittedValues;
        return accepted;
    }

    public static bool IsFieldRequired(PromptField field, IReadOnlyDictionary<string, string> values)
    {
        if (field.IsRequired) return true;
        if (string.IsNullOrWhiteSpace(field.RequiredWhenKey)) return false;

        return values.TryGetValue(field.RequiredWhenKey, out var dependencyValue)
            && string.Equals(dependencyValue, field.RequiredWhenValue, StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadControlValue(PromptField field, Control control) => control switch
    {
        TextBox textBox when IsMoneyField(field) && !field.IsMultiline =>
            new string(textBox.Text.Where(char.IsDigit).ToArray()),
        TextBox textBox => textBox.Text.Trim(),
        DatePicker datePicker => ReadDatePickerValue(datePicker),
        ComboBox combo => (combo.SelectedValue as string) ?? string.Empty,
        _ => string.Empty
    };

    private static string ReadDatePickerValue(DatePicker datePicker)
    {
        datePicker.ApplyTemplate();
        var editor = datePicker.Template?.FindName("PART_TextBox", datePicker) as TextBox;
        var visibleValue = (editor?.Text ?? datePicker.Text)?.Trim();
        if (!string.IsNullOrWhiteSpace(visibleValue))
        {
            var formats = new[] { "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy", "d-M-yyyy" };
            if (DateTime.TryParseExact(visibleValue, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var exactDate))
            {
                return exactDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }

            var cultures = new[] { new CultureInfo("vi-VN"), CultureInfo.InvariantCulture, CultureInfo.CurrentCulture };
            foreach (var culture in cultures)
            {
                if (DateTime.TryParse(visibleValue, culture, DateTimeStyles.AllowWhiteSpaces, out var parsed))
                {
                    return parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }
            }

            return visibleValue;
        }

        return datePicker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

    public static bool IsMoneyField(PromptField field)
    {
        var key = field.Key.ToLowerInvariant();
        var label = field.Label.ToLowerInvariant();
        return key.Contains("fee") || key.Contains("amount") || key.Contains("price") || key.Contains("salary")
            || key.Contains("cost") || key.Contains("rate") || key.Contains("advance") || key.Contains("bonus")
            || key.Contains("deduction") || key.Contains("balance") || key.Contains("opening")
            || key.Contains("discount") || key.Contains("refund")
            || label.Contains("học phí") || label.Contains("tiền") || label.Contains("giá") || label.Contains("lương")
            || label.Contains("chi phí") || label.Contains("thù lao") || label.Contains("ứng") || label.Contains("cấn trừ")
            || label.Contains("thưởng") || label.Contains("khấu trừ") || label.Contains("số dư") || label.Contains("đầu kỳ")
            || label.Contains("giảm giá") || label.Contains("hoàn");
    }

    public static bool TryParseVnd(string? text, decimal min, decimal max, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim()
            .Replace("vnđ", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("vnd", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("đ", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();

        // Distinguish decimal suffix (e.g. "250000.00" from InvariantCulture) vs vi-VN thousands ("500.000").
        if (System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"^\d+\.\d{1,2}$"))
        {
            if (decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var invariantValue)
                && invariantValue >= min && invariantValue <= max)
            {
                value = invariantValue;
                return true;
            }
        }

        if ((decimal.TryParse(trimmed, NumberStyles.Number, ViCulture, out var parsed)
             || decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.CurrentCulture, out parsed)
             || decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out parsed))
            && parsed >= min && parsed <= max)
        {
            value = parsed;
            return true;
        }

        return false;
    }

    private static IReadOnlyList<PromptOption> BuildTimeOptions(string? initialValue)
    {
        var values = Enumerable.Range(0, 24 * 4)
            .Select(index => TimeSpan.FromMinutes(index * 15).ToString(@"hh\:mm", CultureInfo.InvariantCulture))
            .ToList();
        if (TimeSpan.TryParseExact(initialValue, @"hh\:mm", CultureInfo.InvariantCulture, out var initialTime)
            && initialTime >= TimeSpan.Zero && initialTime < TimeSpan.FromDays(1)
            && !values.Contains(initialValue!, StringComparer.Ordinal))
        {
            values.Add(initialValue!);
            values.Sort((left, right) => string.CompareOrdinal(left, right));
        }

        return values.Select(value => new PromptOption(value, value)).ToList();
    }

    public static void AttachCurrencyFormatting(TextBox box)
    {
        var isFormatting = false;
        box.TextChanged += (_, _) =>
        {
            if (isFormatting) return;
            isFormatting = true;
            try
            {
                var rawText = box.Text;
                var caretIndex = box.CaretIndex;
                var digitsBeforeCaret = 0;
                for (int i = 0; i < Math.Min(caretIndex, rawText.Length); i++)
                {
                    if (char.IsDigit(rawText[i])) digitsBeforeCaret++;
                }

                var onlyDigits = new string(rawText.Where(char.IsDigit).ToArray());
                if (string.IsNullOrEmpty(onlyDigits))
                {
                    box.Text = "0";
                    box.CaretIndex = 1;
                }
                else
                {
                    if (decimal.TryParse(onlyDigits, NumberStyles.Number, CultureInfo.InvariantCulture, out var num))
                    {
                        var formatted = string.Format(new CultureInfo("vi-VN"), "{0:N0}", num);
                        box.Text = formatted;

                        var newCaret = 0;
                        var countedDigits = 0;
                        for (int i = 0; i < formatted.Length; i++)
                        {
                            if (char.IsDigit(formatted[i])) countedDigits++;
                            if (countedDigits <= digitsBeforeCaret) newCaret = i + 1;
                        }
                        box.CaretIndex = Math.Min(newCaret, formatted.Length);
                    }
                }
            }
            finally
            {
                isFormatting = false;
            }
        };
    }
}
