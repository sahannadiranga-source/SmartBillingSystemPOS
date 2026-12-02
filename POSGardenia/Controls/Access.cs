using System.Windows;

namespace POSGardenia.Controls
{
    // Marks a button / card as a feature that needs a permission: <Button controls:Access.Key="pos.pay" .../>.
    // Several keys separated by commas mean "any of them". People without it never see the feature
    // (MainWindow.ApplyAccess sets the visibility when someone signs in).
    public static class Access
    {
        public static readonly DependencyProperty KeyProperty =
            DependencyProperty.RegisterAttached("Key", typeof(string), typeof(Access), new PropertyMetadata(""));

        public static string GetKey(DependencyObject element) => (string)element.GetValue(KeyProperty);

        public static void SetKey(DependencyObject element, string value) => element.SetValue(KeyProperty, value);
    }
}
