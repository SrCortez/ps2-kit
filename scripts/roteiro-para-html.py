# Converte um roteiro de teste (Markdown) em HTML pronto para imprimir em A4.
# Uso: python scripts/roteiro-para-html.py roteiro.md roteiro.html
# Depois: msedge --headless --no-pdf-header-footer --print-to-pdf=roteiro.pdf file:///.../roteiro.html
# Uma quebra de página antes do título "# Noite 2".
import re,sys,html
src,dst=sys.argv[1],sys.argv[2]
L=open(src,encoding='utf-8').read().split('\n')
def inl(t):
    t=html.escape(t,quote=False)
    t=re.sub(r'\*\*(.+?)\*\*',r'<b>\1</b>',t)
    t=re.sub(r'`(.+?)`',r'<code>\1</code>',t)
    t=t.replace('[ ]','<span class="cx"></span>')
    t=re.sub(r'_{6,}','<span class="ln"></span>',t)
    return t
out=[];i=0;para=[]
def flush():
    global para
    if para:
        t=' '.join(para)
        cls=' class="campo"' if '<span class="ln">' in inl(t) else ''
        out.append(f'<p{cls}>{inl(t)}</p>'); para=[]
first_h1=True
while i<len(L):
    s=L[i]
    if not s.strip(): flush(); i+=1; continue
    if s.startswith('|'):
        flush(); rows=[]
        while i<len(L) and L[i].startswith('|'):
            if not re.match(r'^\|[-| ]+\|$',L[i]): rows.append([c.strip() for c in L[i].strip('|').split('|')])
            i+=1
        h=''.join(f'<th>{inl(c)}</th>' for c in rows[0])
        b=''.join('<tr>'+''.join(f'<td>{inl(c)}</td>' for c in r)+'</tr>' for r in rows[1:])
        out.append(f'<table><thead><tr>{h}</tr></thead><tbody>{b}</tbody></table>'); continue
    m=re.match(r'^(#{1,3}) (.*)',s)
    if m:
        flush(); n=len(m.group(1))
        if n==1 and m.group(2).startswith('Noite 2'): out.append('<div class="quebra"></div>')
        if n==1: first_h1=False
        out.append(f'<h{n}>{inl(m.group(2))}</h{n}>'); i+=1; continue
    if s.strip()=='---': flush(); i+=1; continue
    if s.startswith('- [ ]'):
        flush(); opts=[o.strip() for o in s[2:].split('[ ]') if o.strip()]
        out.append('<div class="opcoes">'+''.join(f'<span class="op"><span class="cx"></span>{inl(o)}</span>' for o in opts)+'</div>'); i+=1; continue
    m=re.match(r'^(- |\d+\. )(.*)',s)
    if m:
        flush(); tag='ol' if m.group(1)[0].isdigit() else 'ul'; items=[]
        while i<len(L) and re.match(r'^(- |\d+\. )',L[i]) and not L[i].startswith('- [ ]'):
            t=re.sub(r'^(- |\d+\. )','',L[i]); i+=1
            while i<len(L) and L[i].startswith('  ') : t+=' '+L[i].strip(); i+=1
            items.append(f'<li class="campo">{inl(t)}</li>' if '___' in t else f'<li>{inl(t)}</li>')
        out.append(f'<{tag}>'+''.join(items)+f'</{tag}>'); continue
    para.append(s.strip()); i+=1
flush()
css='''@page{size:A4;margin:14mm 14mm 16mm}
body{font-family:"Segoe UI",Arial,sans-serif;font-size:10.5pt;color:#111;line-height:1.38}
h1{font-size:17pt;margin:14pt 0 6pt;border-bottom:2pt solid #111;padding-bottom:3pt}
h2{font-size:12.5pt;margin:12pt 0 4pt}
h3{font-size:11.5pt;margin:13pt 0 3pt;padding:3pt 6pt;background:#eee;border-left:4pt solid #111;break-after:avoid}
p{margin:3pt 0}ul,ol{margin:3pt 0 3pt 16pt;padding:0}li{margin:1pt 0}li.campo{margin:7pt 0}
code{font-family:Consolas,monospace;font-size:9.5pt}
.cx{display:inline-block;width:10pt;height:10pt;border:1.2pt solid #111;border-radius:2pt;vertical-align:-1.5pt;margin-right:5pt}
.opcoes{display:flex;flex-wrap:wrap;gap:4pt 16pt;margin:5pt 0 6pt}.op{white-space:nowrap}
p.campo,li.campo{display:flex;align-items:flex-end;gap:6pt;margin:6pt 0 7pt}
.ln{flex:1;min-width:60pt;border-bottom:0.8pt solid #444;height:12pt;display:inline-block}
table{border-collapse:collapse;width:100%;margin:5pt 0 7pt;break-inside:avoid}
th,td{border:0.8pt solid #555;padding:4pt 6pt;text-align:left;vertical-align:middle}
th{background:#eee;font-size:9.5pt}td{height:16pt}td .cx{margin:0}
.quebra{break-before:page}'''
open(dst,'w',encoding='utf-8').write(f'<!DOCTYPE html><html lang="pt-BR"><head><meta charset="utf-8"><title>Roteiro do testador</title><style>{css}</style></head><body>{"".join(out)}</body></html>')
