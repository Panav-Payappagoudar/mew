using Browser.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Browser.UI;

public sealed class SidebarRowTemplateSelector : DataTemplateSelector
{
    public DataTemplate? TabTemplate { get; set; }
    public DataTemplate? GroupHeaderTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => item switch
    {
        SidebarGroupHeaderViewModel => GroupHeaderTemplate,
        _ => TabTemplate
    };

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        SidebarGroupHeaderViewModel => GroupHeaderTemplate,
        _ => TabTemplate
    };
}
