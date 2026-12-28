import {createHash} from 'node:crypto'; import {BatchTranslator, TranslatorBacking} from '@browsermt/bergamot-translator/translator.js';
const base='https://firefox.settings.services.mozilla.com/v1/buckets/main/collections/translations-models/records';
const recs=(await (await fetch(base)).json()).data; console.log(recs.length, JSON.stringify(recs[0]), JSON.stringify(recs.find(r=>r.filter_expression)));
const by={}; for(const r of recs){const k=r.fromLang+'-'+r.toLang; (by[k]??=[]).push([r.fileType,r.name,r.version,r.attachment.size,(r.filter_expression||'').slice(0,60)].join(' '))}
for(const k of Object.keys(by).sort()) console.log(k, by[k].join(' | '));
const all=await fetch(base,{method:'HEAD'}); console.log('etag',all.headers.get('etag'));
const pick=(f,t)=>{const o={};for(const r of recs.filter(r=>r.fromLang==f&&r.toLang==t&&!r.filter_expression)) if(!o[r.fileType]||parseFloat(r.version)>=parseFloat(o[r.fileType].version)) o[r.fileType]=r; return o};
class B extends TranslatorBacking{ async loadModelRegistery(){return [['nl','en'],['en','nl'],['de','en'],['fr','en']].map(([from,to])=>({from,to,files:{}}))}
 async loadTranslationModel({from,to}){const p=pick(from,to),g={};for(const [k,r] of Object.entries(p)){const b=await (await fetch('https://firefox-settings-attachments.cdn.mozilla.net/'+r.attachment.location)).arrayBuffer(); console.log(k,r.name,b.byteLength==r.attachment.size,createHash('sha256').update(Buffer.from(b)).digest('hex')==r.attachment.hash);g[k]=b}
  return {model:g.model,shortlist:g.lex,vocabs:g.vocab?[g.vocab]:[g.srcvocab,g.trgvocab],qualityModel:null,config:p.model.name.endsWith('intgemm8.bin')?{'gemm-precision':'int8shiftAll'}:{}}}}
const T=new BatchTranslator({},new B({}));
for(const [from,to,html,text] of [['nl','en',true,'De <i data-n="1">grote <i data-n="2">bruine</i> hond</i> springt over het hek &amp; loopt weg. <i data-n="3">Lees meer</i>'],['nl','en',false,'Dit is een test. Kan je dit even nakijken?'],['en','nl',true,'Click <i data-n="1">here</i> to open the <i data-n="2">settings</i> of your browser.'],['fr','nl',true,'Le <i data-n="1">gouvernement</i> a annoncé hier de nouvelles mesures.'],['de','en',true,'a &lt; b und <i data-n="4"></i> c']]){
 const s=Date.now(); try{const r=await T.translate({from,to,html,text}); console.log(from,to,Date.now()-s+'ms',r.target.text)}catch(e){console.log('FOUT',e.message)} }
const s=Date.now(); await Promise.all(Array.from({length:200},(_,i)=>T.translate({from:'nl',to:'en',html:false,text:'Zin nummer '+i+' gaat over het weer van morgen en de files op de autosnelweg richting Gent.'}))); console.log('200 zinnen',Date.now()-s,'ms');
process.exit(0)
