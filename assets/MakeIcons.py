from pathlib import Path

from PIL import Image, ImageDraw


OUTPUT = Path(__file__).resolve().parent
MASTER_SIZE = 256


def keycap(led_color):
    image = Image.new("RGBA", (MASTER_SIZE, MASTER_SIZE))
    draw = ImageDraw.Draw(image)

    def box(x0, y0, x1, y1):
        return (x0 * 4, y0 * 4, x1 * 4, y1 * 4)

    draw.rounded_rectangle(box(4, 8, 60, 60), radius=52, fill="#101522")
    draw.rounded_rectangle(
        box(4, 4, 60, 55), radius=52, fill="#212b3d", outline="#8c9cb5", width=7
    )
    draw.rounded_rectangle(
        box(7, 7, 57, 52), radius=44, outline="#39465e", width=3
    )

    arrow = [(13, 29), (26, 16), (39, 29), (32, 29), (32, 38),
             (20, 38), (20, 29)]
    draw.polygon([(x * 4, y * 4) for x, y in arrow], fill="#f7fbff")
    draw.rounded_rectangle(box(19, 42, 33, 46), radius=5, fill="#f7fbff")

    draw.ellipse(box(42, 11, 55, 24), fill="#111827")
    draw.ellipse(box(43.5, 12.5, 53.5, 22.5), fill=led_color)
    return image


def save_icon(name, color, sizes):
    image = keycap(color)
    image.save(OUTPUT / (name + ".ico"), sizes=[(size, size) for size in sizes])
    return image


if __name__ == "__main__":
    tray_sizes = (16, 20, 24, 32, 40, 48, 64)
    active = save_icon("AIAgent-CapslockBlinker", "#66f4b2", (*tray_sizes, 128, 256))
    save_icon("Idle", "#8291a9", tray_sizes)
    save_icon("Warning", "#ffc46b", tray_sizes)
    active.save(OUTPUT / "AIAgent-CapslockBlinker.png")
