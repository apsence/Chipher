using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Chipher.Helpers;

public static class InlineBadgeHelper
{
    public static InlineUIContainer Create(TextBlock owner, string text)
    {
        var badge = new ContentControl
        {
            Style = (Style)owner.FindResource("BadgeTextStyle"),
            Content = text,
            VerticalAlignment = VerticalAlignment.Center
        };

        return new InlineUIContainer(badge)
        {
            BaselineAlignment = BaselineAlignment.Center
        };
    }
    
    public static void Append(TextBlock owner, string text)
        => owner.Inlines.Add(Create(owner, text));
}
