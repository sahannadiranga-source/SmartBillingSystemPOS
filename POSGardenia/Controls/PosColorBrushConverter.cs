using POSGardenia.Models;
using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace POSGardenia.Controls
{
    // A colour name -> its brush, for the little sample beside each name in the colour list.
    public class PosColorBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            new SolidColorBrush(PosColors.Resolve(value as string, isKitchen: false).Background);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }
}
