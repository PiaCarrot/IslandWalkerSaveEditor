"""Extract IslandWalker move compatibility from the linked game tables."""
import re
import struct
import sys
from pathlib import Path

game = Path(sys.argv[1])
resources = Path(__file__).resolve().parents[1] / 'PKHeX.WinForms/Resources'
rom = (game/'pokeiw.gbc').read_bytes()
sym = {name: int(b,16)*0x4000+int(a,16)%0x4000 for b,a,name in
       re.findall(r'^(\w+):(\w+) ([\w.]+)$', (game/'pokeiw.sym').read_text(), re.M)}
catalog = [line.split('\t') for line in (resources/'IslandWalker.tsv').read_text().splitlines()]
species = {name:int(i) for kind,i,name in catalog if kind=='Species'}
moves = {name:int(i) for kind,i,name in catalog if kind=='Move'}
def word(offset):
    return struct.unpack_from('<H',rom,offset)[0]
def group(index, firsts, labels, stride):
    for first,label in reversed(list(zip(firsts,labels))):
        if index >= first: return sym[label]+(index-first)*stride
def linked(offset):
    return offset//0x4000*0x4000+word(offset)%0x4000
def words(offset, end):
    while (value:=word(offset)) != end:
        yield value
        offset += 2

firsts = [1,species['Chikorita'],species['Poochyena'],species['Lapras Partner']]
stats_firsts = [*firsts[:3],0,0,firsts[-1]]
# BaseData4 and BaseData5 begin at the first species in each source list.
for position,region in [(3,'sinnoh'),(4,'other')]:
    first = re.search(r'base_stats/\w+/(\w+)\.asm', (game/f'data/pokemon/base_stats_{region}.asm').read_text())[1]
    stats_firsts[position]=species[first.replace('_',' ').title()]
evo_tables = ['EvosAttacksPointers1','EvosAttacksPointers2','EvosAttacksPointers3','FormsEvosAttacksPointers']
egg_tables = ['EggMovePointers1','EggMovePointers2','EggMovePointers3','FormsEggMovePointers']
base_tables = ['BaseData1','BaseData2','BaseData3','BaseData4','BaseData5','FormsBaseData']
machines = list(words(sym['TMHMMoves'],0))
stride = sym['wCurBaseDataEnd']-sym['wCurBaseData']
flags = sym['wBaseTMHM']-sym['wCurBaseData']
sets = [set() for _ in range(len(species)+1)]
parents = [set() for _ in sets]
for i in range(1,len(sets)):
    p = linked(group(i,firsts,evo_tables,2))
    while method:=rom[p]:
        assert 1<=method<=26
        length=rom[sym['EvolutionRecordLengths']+method-1]
        p += length+1
        if method!=26: # EVOLVE_NEVER marks ancestry without a gameplay evolution.
            parents[word(p-2)].add(i)
    p+=1
    while rom[p]:
        sets[i].add(word(p+1))
        p+=3
    p=group(i,firsts,egg_tables,3)
    egg=rom[p]*0x4000+word(p+1)%0x4000
    sets[i].update(m for m in words(egg,65535) if 0<m<=max(moves.values()))
    base=group(i,stats_firsts,base_tables,stride)+flags
    sets[i].update(m for bit,m in enumerate(machines) if rom[base+bit//8] & (1<<(bit%8)))
    assert all(0<m<=max(moves.values()) for m in sets[i]), i

# Battle transformations retain the original Pokémon's moves.
for name,i in species.items():
    if ' Mega' in name or name in ('Marshadow Zenith','Aegislash Shield','Mimikyu Busted','Cherrim Sunshine'):
        parents[i].add(word(sym['FormBaseSpecies']+2*(i-firsts[-1])))
parents[species['Shedinja']].add(species['Nincada'])
sets[species['Pichu']].add(moves['Volt Tackle'])
sets[species['Dratini']].update(words(sym['GiveDratini.Moveset0'],0))
for n in range((sym['OddEggMoves']-sym['OddEggSpecies'])//2):
    i=word(sym['OddEggSpecies']+n*2)
    sets[i].update(word(sym['OddEggMoves']+n*8+j*2) for j in range(4))
sets[species['Smeargle']].update(set(moves.values())-{moves['Struggle']})
while True:
    before=sum(map(len,sets))
    for i,sources in enumerate(parents):
        for parent in sources: sets[i].update(sets[parent])
    if sum(map(len,sets))==before: break

row_size=(max(moves.values())+8)//8
data=bytearray(len(sets)*row_size)
for i,learns in enumerate(sets):
    for m in learns|{0}: data[i*row_size+m//8] |= 1<<(m%8)
(resources/'IslandWalkerLearnsets.bin').write_bytes(struct.pack('<HH',len(sets),row_size)+data)
assert moves['Splash'] in sets[species['Magikarp']] and moves['Flamethrower'] not in sets[species['Magikarp']]
print(f'{len(species)} learnsets, {len(machines)} machine/tutor moves')
