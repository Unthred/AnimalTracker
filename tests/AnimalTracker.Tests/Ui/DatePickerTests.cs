using AnimalTracker.Components.UI;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace AnimalTracker.Tests.Ui;

public sealed class DatePickerTests : BunitTestBase
{
    [Theory]
    [InlineData("12/11/2025", "2025-11-12")]
    [InlineData("31/11/2025", null)]
    [InlineData("31/12/9999", null)]
    public void Only_a_whole_date_is_chosen_while_typing(string typed, string? expected)
    {
        DateTime? chosen = null;
        IRenderedComponent<UIDatePicker>? picker = null;
        picker = Render<UIDatePicker>(p => p
            .Add(x => x.NullableValue, null)
            .Add(x => x.NullableValueChanged, date =>
            {
                chosen = date;
                picker!.Render(again => again.Add(x => x.NullableValue, date)); // as a page with @bind does
            }));
        picker.Find("button").Click();

        foreach (var character in typed)
            picker.Find("input").Input(picker.Find("input").GetAttribute("value") + character);

        Assert.Equal(expected, chosen?.ToString("yyyy-MM-dd"));
    }
}
