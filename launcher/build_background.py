"""Build a consistent backdrop from the supplied illustration, without redrawing it."""
from pathlib import Path
from PIL import Image, ImageFilter

root=Path(__file__).resolve().parent.parent
assets=root/'launcher/assets'
art=Image.open(assets/'launcher-art-boar.png').convert('RGB')
old=Image.open(root/'generated/launcher-layout-before-art.png').convert('RGB')
# Use the reconstructed emblem from the cover reference as a separate layer.
emblem=Image.open(assets/'reference-emblem.png').convert('RGBA')
alpha=emblem.getchannel('A').filter(ImageFilter.MinFilter(3)).filter(ImageFilter.MaxFilter(3))
emblem.putalpha(alpha.point(lambda value: value if value >= 24 else 0))
emblem=emblem.crop(emblem.getbbox())
emblem.thumbnail((385,445),Image.Resampling.LANCZOS)
width,height=1584,992
art_height=950
art=art.resize((round(art.width*art_height/art.height),art_height),Image.Resampling.LANCZOS)
left,top=252,(height-art.height)//2
right=left+art.width
strip=Image.new('RGB',(width,art.height))
strip.paste(art.crop((0,0,1,art.height)).resize((left,art.height)),(0,0))
strip.paste(art,(left,0))
strip.paste(art.crop((art.width-1,0,art.width,art.height)).resize((width-right,art.height)),(right,0))
background=Image.new('RGB',(width,height))
background.paste(strip.crop((0,0,width,1)).resize((width,top)),(0,0))
background.paste(strip,(0,top))
background.paste(strip.crop((0,art.height-1,width,art.height)).resize((width,height-top-art.height)),(0,top+art.height))
background.paste(emblem,(320-emblem.width//2,28),emblem)
# Keep only the window control glyphs; the backdrop has no perimeter frame.
for box in [(1475,26,1502,48),(1532,26,1558,48)]:
    for y in range(box[1],box[3]):
        for x in range(box[0],box[2]):
            pixel=old.getpixel((x,y))
            if min(pixel)<170:background.putpixel((x,y),pixel)
background.save(assets/'launcher-layout.png',format='PNG')
print('Unified original-art background with clean independent emblem; character illustration unchanged.')
