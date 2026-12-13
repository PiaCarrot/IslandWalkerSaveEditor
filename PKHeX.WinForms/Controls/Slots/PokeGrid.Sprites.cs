using System.Drawing;
using System.Windows.Forms;
using PKHeX.Drawing.PokeSprite;

namespace PKHeX.WinForms.Controls;

public partial class PokeGrid
{
    public bool InitializeGrid(int width, int height, SpriteBuilder info) => InitializeGrid(width, height, info.Width, info.Height);

    public void SetBackground(Bitmap img)
    {
        if (Application.IsDarkModeEnabled)
            img = Drawing.ImageUtil.CopyChangeOpacity(img, 0.5);
        BackgroundImage = img;
    }
}
