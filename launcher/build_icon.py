"""Convert the red sword master into a transparent multi-resolution Windows icon."""
from pathlib import Path
from PIL import Image

assets = Path(__file__).resolve().parent / 'assets'
source = Image.open(assets / 'sword-icon.png').convert('RGBA')
# Align the sword axis vertically; preserve the master artwork and transparent background.
source = source.rotate(37.73, resample=Image.Resampling.BICUBIC, expand=True)
source = source.crop(source.getbbox())
canvas = Image.new('RGBA', (256, 256), (0, 0, 0, 0))
source.thumbnail((236, 236), Image.Resampling.LANCZOS)
canvas.alpha_composite(source, ((256-source.width)//2, (256-source.height)//2))
canvas.save(assets / 'launcher.ico', sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)])
canvas.save(assets / 'project-sword.ico', sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)])
