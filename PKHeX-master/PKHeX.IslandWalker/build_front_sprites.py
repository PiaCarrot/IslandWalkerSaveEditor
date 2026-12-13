"""Pack the first battle frame and GBC palettes from a built IslandWalker checkout."""
import gzip
import re
import struct
import sys
from pathlib import Path
from PIL import Image, ImageDraw

game = Path(sys.argv[1])
resources = Path(__file__).resolve().parents[1] / 'PKHeX.WinForms/Resources'
symbols = {name: int(bank, 16)*0x4000 + int(addr, 16)%0x4000 for bank, addr, name in
           re.findall(r'^(\w+):(\w+) (\w+)$', (game/'pokeiw.sym').read_text(), re.M)}
rom = (game/'pokeiw.gbc').read_bytes()
def palette(label, index=0):
    offset = symbols[label] + index*8
    return rom[offset:offset+8]

paths = dict(re.findall(r'^(\w+):+\s*INCBIN "([^"]+)/front\.', (game/'gfx/pics.asm').read_text(), re.M))
pointers = (game/'data/pokemon/pic_pointers.asm').read_text()
def pairs(source):
    entries = re.findall(r'^\s*(?:dba (\w+)|dbw (-1), -1)', source, re.M)
    return [a or None for a,b in entries[::2]]
species = pairs(pointers.split('PokemonPicPointers::')[1])
unown = pairs((game/'data/pokemon/unown_pic_pointers.asm').read_text())
karp = pairs((game/'data/pokemon/magikarp_pic_pointers.asm').read_text())
assert len(species)==553 and len(unown)==28 and len(karp)==32
species[418] = unown[0]
records = [(0,0,True,'EggPic',palette('EggPalette'))]
for i,label in enumerate(species[1:],1):
    pal = palette('JumpMagikarpPalettes') if i==129 else palette('PokemonPalettes',i)
    records.append((i,0,False,label,pal))
records.extend((418,i+1,False,label,palette('PokemonPalettes',418)) for i,label in enumerate(unown[1:],1))
records.extend((129,i,False,label,palette('JumpMagikarpPalettes',i)) for i,label in enumerate(karp[1:],1))
records.extend([(71,1,False,'JamesVictreebelFrontpic',palette('JamesVictreebelPalette')),
                (95,1,False,'BrunoOnixFrontpic',palette('PokemonPalettes',95))])
ids = {name.upper().replace(' ','_'):int(i) for kind,i,name in
       (s.split('\t') for s in (resources/'IslandWalker.tsv').read_text().splitlines()) if kind=='Species'}
for name,label in re.findall(r'^\s*dw (\w+)\s+dba (\w+EggPic)', pointers, re.M):
    records.append((ids[name],0,True,label,palette(label[:-3]+'Palette')))

packed = bytearray(palette('PinkanPalette') + struct.pack('<H',len(records)))
for species_id,form,egg,label,pal in records:
    path = game/paths[label]
    with Image.open(path/'front.png') as png:
        width = png.width
    tiles = (path/'front.2bpp').read_bytes()
    assert width%8==0 and width<=56 and len(tiles)>=width*width//4,(label,width)
    pixels = bytearray(width*width)
    for y in range(width):
        for x in range(width):
            p = ((y//8)*(width//8)+x//8)*16 + 2*(y%8)
            bit = 7-x%8
            pixels[y*width+x] = (tiles[p]>>bit & 1) | (tiles[p+1]>>bit & 1)<<1
    frame = Image.frombytes('L',(width,width),bytes(pixels))
    # Only exterior white becomes transparent; keep enclosed white face/body details.
    for n in range(width):
        for xy in ((n,0),(0,n),(n,width-1),(width-1,n)):
            if frame.getpixel(xy)==0: ImageDraw.floodfill(frame,xy,4)
    assert frame.getextrema()[0]<4,label
    packed += struct.pack('<HBBB',species_id,form,egg,width) + pal + frame.tobytes()
(resources/'IslandWalkerFrontSprites.gz').write_bytes(gzip.compress(bytes(packed),mtime=0))
print(f'Packed {len(records)} battle front frames')
