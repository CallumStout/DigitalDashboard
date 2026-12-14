using System;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DigitalDashboard.Views;

public partial class SearchKeyboard : UserControl
{
    private bool _shift;
    private bool _symbols;

    public TextBox? Target { get; set; }
    public event Action? Dismissed;

    public SearchKeyboard()
    {
        InitializeComponent();
        UpdateKeys();
    }

    public void Reset()
    {
        _shift = _symbols = false;
        UpdateKeys();
    }

    private void UpdateKeys()
    {
        SetRow(TopRow, _symbols ? "1234567890" : "qwertyuiop");
        SetRow(MiddleRow, _symbols ? "@#£&-+()/" : "asdfghjkl");
        SetRow(BottomRow, _symbols ? ".,'?!:;" : "zxcvbnm");
        Shift.IsEnabled = !_symbols;
        Shift.Content = _shift ? "Lower" : "Shift";
        Symbols.Content = _symbols ? "ABC" : "123";
    }

    private void SetRow(Panel row, string characters)
    {
        if (row.Children.Count == 0)
        {
            foreach (char _ in characters)
            {
                var key = new Button();
                key.Click += TypeCharacter;
                row.Children.Add(key);
            }
        }

        for (int i = 0; i < characters.Length; i++)
        {
            char letter = characters[i];
            ((Button)row.Children[i]).Content = (_shift ? char.ToUpperInvariant(letter) : letter).ToString();
        }
    }

    private void ToggleShift(object? sender, RoutedEventArgs e)
    {
        _shift = !_shift;
        UpdateKeys();
    }

    private void ToggleSymbols(object? sender, RoutedEventArgs e)
    {
        _symbols = !_symbols;
        _shift = false;
        UpdateKeys();
    }

    private void TypeCharacter(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Content: string text })
        {
            Insert(text);
        }
    }

    private void Space(object? sender, RoutedEventArgs e) => Insert(" ");

    private void Insert(string text)
    {
        if (Target is { } input)
        {
            input.SelectedText = text;
            if (_shift)
            {
                Reset();
            }
        }
    }

    private void Backspace(object? sender, RoutedEventArgs e)
    {
        if (Target is not { } input)
        {
            return;
        }

        if (input.SelectionStart == input.SelectionEnd && input.CaretIndex > 0)
        {
            int end = input.CaretIndex;
            int start = StringInfo.ParseCombiningCharacters(input.Text![..end])[^1];
            input.SelectionStart = start;
            input.SelectionEnd = end;
        }

        input.SelectedText = string.Empty;
    }

    private void Clear(object? sender, RoutedEventArgs e) => Target?.Clear();

    private void HideKeyboard(object? sender, RoutedEventArgs e) => Dismissed?.Invoke();
}
