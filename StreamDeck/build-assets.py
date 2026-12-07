"""Generate code-native Stream Deck icons and manifest. Requires Pillow."""
import json
from pathlib import Path
from PIL import Image, ImageDraw

root=Path(__file__).parent/'pl.ttc.mikrofonator3000.sdPlugin'
(root/'images').mkdir(parents=True,exist_ok=True)
actions={'microphone':'Mikrofon — włącz / wyłącz','preset':'Wczytaj preset','effect':'Filtr — włącz / wyłącz','filterpreset':'Preset pojedynczego filtra','monitor':'Odsłuch — włącz / wyłącz','gain':'Zmień głośność','show':'Pokaż aplikację'}
def icon(path,size,kind,active=False,category=False):
 im=Image.new('RGBA',(size,size),(0,0,0,0) if category else (9,14,23,255));d=ImageDraw.Draw(im)
 def line(points,width=4):d.line([(int(x*size/72),int(y*size/72)) for x,y in points],fill=color,width=max(1,int(width*size/72)))
 color=(255,255,255,255) if category else ((91,225,172,255) if active else (106,165,230,255))
 if not category:d.rounded_rectangle((1,1,size-2,size-2),radius=size//7,outline=color,width=max(1,size//36))
 if kind in ('microphone','monitor'):
  d.rounded_rectangle(tuple(int(n*size/72) for n in (29,11,43,33)),radius=max(1,size//11),outline=color,width=max(1,size//24))
  line([(23,26),(23,33),(27,39),(36,42),(45,39),(49,33),(49,26)],3);line([(36,42),(36,48)],3);line([(28,49),(44,49)],3)
 elif kind in ('preset','filterpreset'):
  for y in (16,29,42):line([(19,y),(53,y)],3)
  for x,y in ((28,16),(44,29),(34,42)):line([(x,y-5),(x,y+5)],5)
 elif kind=='gain':line([(20,30),(52,30)],4);line([(36,14),(36,46)],4)
 elif kind=='show':line([(18,15),(54,15),(54,43),(18,43),(18,15)],3);line([(28,49),(44,49)],3)
 else:line([(16,32),(25,32),(30,14),(39,45),(45,25),(56,25)],3)
 im.save(path)
for name in actions:
 for active in (False,True):
  for size,suffix in ((72,''),(144,'@2x')):icon(root/'images'/f'{name}{"-on" if active else ""}{suffix}.png',size,name,active)
for size,suffix in ((28,''),(56,'@2x')):icon(root/f'category{suffix}.png',size,'microphone',category=True)
for size,suffix in ((72,''),(144,'@2x')):icon(root/f'plugin{suffix}.png',size,'microphone')
manifest={'$schema':'https://schemas.elgato.com/streamdeck/plugins/manifest.json','Name':'Mikrofonator 3000','Category':'Mikrofonator 3000','Author':'Wojtek','Description':'Sterowanie mikrofonem, presetami, filtrami i odsłuchem w Mikrofonatorze 3000. Wymaga aplikacji 1.19 lub nowszej.','UUID':'pl.ttc.mikrofonator3000','Version':'1.0.1.0','SDKVersion':2,'CodePath':'bin/MikrofonatorStreamDeck.exe','OS':[{'Platform':'windows','MinimumVersion':'10'}],'Software':{'MinimumVersion':'7.1'},'Icon':'plugin','CategoryIcon':'category','PropertyInspectorPath':'inspector.html','Actions':[]}
for id,name in actions.items():
 manifest['Actions'].append({'UUID':'pl.ttc.mikrofonator3000.'+id,'Name':name,'Icon':'images/'+id,'Controllers':['Keypad'],'UserTitleEnabled':False,'DisableAutomaticStates':True,'States':[{'Image':'images/'+id+suffix,'TitleAlignment':'bottom','FontSize':10} for suffix in ('','-on')]})
(root/'manifest.json').write_text(json.dumps(manifest,ensure_ascii=False,indent=2),encoding='utf-8')
