"""Prepare the reference-matched word artwork; no substitute system font is used."""
from pathlib import Path
from PIL import Image
assets=Path(__file__).resolve().parent/'assets'
master=Image.open(assets/'reference-lettering.png').convert('RGBA')
rows=[('project',(0,30,1024,320)),('fortress',(0,340,1024,590)),('subtitle',(0,610,1024,790)),('play',(0,810,1024,1040)),('settings',(0,1050,1024,1285)),('exit',(0,1300,1024,1536))]
for name,box in rows:
    image=master.crop(box)
    alpha=image.getchannel('A').point(lambda value:255 if value>=128 else 0)
    image.putalpha(alpha)
    image=image.crop(image.getbbox())
    if name in ('project','fortress'):
        alpha=image.getchannel('A')
        ink=Image.blend(image.convert('RGB'),Image.new('RGB',image.size,(224,217,207)),0.18)
        ink.putalpha(alpha)
        image=ink
    image.save(assets/('letter-'+name+'.png'))
    print(name,image.size)
