using System.Windows.Media;

namespace POSGardenia.Models
{
    // The colours a category can give its product buttons on the POS screen.
    // "Automatic" (no colour chosen) = teal for kitchen categories, blue for everything else.
    public static class PosColors
    {
        public const string Automatic = "Automatic";

        private static readonly Color White = Colors.White;
        private static readonly Color Dark = Color.FromRgb(0x0F, 0x17, 0x2A);

        // Strong colours only (no pale ones), each with the text colour that reads clearly on it:
        // white on the deep colours, near-black on the bright ones. Listed in rainbow order.
        private static readonly (string Name, Color Background, Color Text)[] Palette =
        {
            ("Red",          Color.FromRgb(0xDC, 0x26, 0x26), White),
            ("Maroon",       Color.FromRgb(0x7F, 0x1D, 0x1D), White),
            ("Crimson",      Color.FromRgb(0xBE, 0x12, 0x3C), White),
            ("Pink",         Color.FromRgb(0xDB, 0x27, 0x77), White),
            ("Magenta",      Color.FromRgb(0xA2, 0x1C, 0xAF), White),
            ("Purple",       Color.FromRgb(0x7E, 0x22, 0xCE), White),
            ("Violet",       Color.FromRgb(0x5B, 0x21, 0xB6), White),
            ("Indigo",       Color.FromRgb(0x43, 0x38, 0xCA), White),
            ("Navy",         Color.FromRgb(0x1E, 0x3A, 0x8A), White),
            ("Blue",         Color.FromRgb(0x1F, 0x6F, 0xEB), White),
            ("Sky blue",     Color.FromRgb(0x38, 0xBD, 0xF8), Dark),
            ("Cyan",         Color.FromRgb(0x0E, 0x74, 0x90), White),
            ("Teal",         Color.FromRgb(0x0F, 0x76, 0x6E), White),
            ("Dark green",   Color.FromRgb(0x14, 0x53, 0x2D), White),
            ("Green",        Color.FromRgb(0x15, 0x80, 0x3D), White),
            ("Lime",         Color.FromRgb(0x84, 0xCC, 0x16), Dark),
            ("Olive",        Color.FromRgb(0x4D, 0x5E, 0x0F), White),
            ("Yellow",       Color.FromRgb(0xFA, 0xCC, 0x15), Dark),
            ("Amber",        Color.FromRgb(0xF5, 0x9E, 0x0B), Dark),
            ("Orange",       Color.FromRgb(0xF9, 0x73, 0x16), Dark),
            ("Burnt orange", Color.FromRgb(0xC2, 0x41, 0x0C), White),
            ("Brown",        Color.FromRgb(0x78, 0x35, 0x0F), White),
            ("Slate",        Color.FromRgb(0x47, 0x55, 0x69), White),
            ("Black",        Color.FromRgb(0x11, 0x18, 0x27), White),
        };

        public static readonly string[] Names = Palette.Select(p => p.Name).ToArray();

        public static string[] Choices => new[] { Automatic }.Concat(Names).ToArray();

        // Anything unknown (or blank) counts as Automatic. "Light red" is the old pale colour: it is now Red.
        public static string? Normalize(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return null;

            string wanted = name.Trim();
            if (string.Equals(wanted, "Light red", StringComparison.OrdinalIgnoreCase))
                wanted = "Red";

            return Names.FirstOrDefault(n => string.Equals(n, wanted, StringComparison.OrdinalIgnoreCase));
        }

        public static (Color Background, Color Text) Resolve(string? name, bool isKitchen)
        {
            string picked = Normalize(name) ?? (isKitchen ? "Teal" : "Blue");
            var colour = Palette.First(p => p.Name == picked);
            return (colour.Background, colour.Text);
        }
    }
}
