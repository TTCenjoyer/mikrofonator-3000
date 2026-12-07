'use strict';
let socket, uuid, action, settings={}, catalog={};
const effects={Eq:'Korektor EQ',HighPass:'Górnoprzepustowy',LowPass:'Dolnoprzepustowy',Distortion:'Przester',Normalizer:'Normalizator',Compression:'Kompresor',Pitch:'Wysokość głosu',Preverb:'Preverb',Reverb:'Reverb',Echo:'Echo',Gate:'Bramka szumów',Denoise:'Redukcja szumów',Aec:'Usuwanie echa rozmówcy'};
const presets={NormalUsage:'Normal usage',Reference:'Alastor',Clean:'Czysty',Studio:'Studio',Radio:'Telefon',Megaphone:'Megafon',Anonymous:'Anonim'};
function send(event,payload){if(socket?.readyState===1)socket.send(JSON.stringify({event,context:uuid,...(event==='sendToPlugin'?{action}:{}),payload}));}
function refresh(){send('sendToPlugin',{command:'catalog'});}
function save(){send('setSettings',settings);}
function select(id,label,choices,fallback){
 const field=document.createElement('label');field.textContent=label;
 const el=document.createElement('select');el.id=id;
 for(const [value,name] of choices){const option=document.createElement('option');option.value=value;option.textContent=name;el.append(option);}
 const value=settings[id]??fallback;
 if(![...el.options].some(o=>o.value===value)&&value){const o=document.createElement('option');o.value=value;o.textContent=value+' (niedostępny)';el.append(o);}
 el.value=value;
 el.onchange=()=>{settings[id]=el.value;if(id==='effect')settings.filterPreset='';save();if(id==='effect')render();};
 document.getElementById('fields').append(field,el);
}
function render(){
 document.getElementById('fields').replaceChildren();
 const type=action.split('.').pop();
 if(['microphone','monitor','effect'].includes(type))select('mode','Działanie',[['toggle','Przełącz'],['on','Włącz'],['off','Wyłącz']],'toggle');
 if(type==='preset')select('preset','Preset',(catalog.presets??Object.entries(presets).map(([id,name])=>({id,name}))).map(p=>[p.id,p.name]),'NormalUsage');
 if(['effect','filterpreset'].includes(type))select('effect','Filtr',Object.entries(effects).filter(([id])=>type!=='filterpreset'||id!=='Aec'),type==='effect'?'Reverb':'Eq');
 if(type==='filterpreset'){
  const items=catalog.filterPresets?.[settings.effect??'Eq']??[];
  select('filterPreset','Zapisany preset',[['','Wybierz preset…'],...items.map(p=>[p.id,p.name])],'');
  const label=document.createElement('label'), box=document.createElement('input');box.type='checkbox';box.checked=settings.enable!==false;
  box.onchange=()=>{settings.enable=box.checked;save();};label.append(box,' Włącz filtr przy wczytaniu');document.getElementById('fields').append(label);
 }
 if(type==='gain'){
  select('channel','Kanał',[['output','Wyjście'],['input','Wejście']],'output');
  const label=document.createElement('label');label.textContent='Zmiana głośności (dB)';
  const input=document.createElement('input');input.type='number';input.min=-24;input.max=24;input.step=0.5;input.value=settings.delta??1;
  input.onchange=()=>{const n=Number(input.value);if(Number.isFinite(n)&&Math.abs(n)<=24){settings.delta=n;save();}};document.getElementById('fields').append(label,input);
 }
}
function connectElgatoStreamDeckSocket(port,inspectorUUID,registerEvent,info,actionInfo){
 const initial=JSON.parse(actionInfo);uuid=inspectorUUID;action=initial.action;settings=initial.payload.settings??{};
 socket=new WebSocket('ws://127.0.0.1:'+port);
 socket.onopen=()=>{socket.send(JSON.stringify({event:registerEvent,uuid}));render();refresh();};
 socket.onmessage=({data})=>{const message=JSON.parse(data);
  if(message.event==='sendToPropertyInspector'){catalog=message.payload??{};document.getElementById('status').textContent=catalog.ok?'Połączono z aplikacją '+catalog.version:catalog.error??'Brak połączenia';render();}
  if(message.event==='didReceiveSettings'){settings=message.payload.settings??{};render();}
 };
 socket.onclose=()=>document.getElementById('status').textContent='Połączenie ze Stream Deckiem zostało zamknięte.';
}
document.getElementById('refresh').onclick=refresh;
