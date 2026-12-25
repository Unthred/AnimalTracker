using AnimalTracker.Components.UI;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace AnimalTracker.Tests.Ui;

public sealed class DatePickerTests : BunitTestBase
{
    [Fact]
    public void A_date_can_be_typed_character_by_character()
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

        foreach (var character in "12/11/2025")
            picker.Find("input").Input(picker.Find("input").GetAttribute("value") + character);

        Assert.Equal(new DateTime(2025, 11, 12), chosen);
    }
}
