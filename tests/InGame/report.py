import sys,glob,os,subprocess,html
out,ys=sys.argv[1],sys.argv[2]
parts={}
for l in subprocess.check_output([ys]).decode().splitlines():
    n,y=l.split('\t'); parts.setdefault(float(y),[]).append(n)
def f(k):
    t=('%.2f'%k).rstrip('0').rstrip('.')
    return t
rows=[]
for kt in sorted(parts):
    for ang in ('','close','high','north','wave'):
        cells=''
        for env in ('air','land','water'):
            c=''
            for ts in ('0','5','30','60','90'):
                n='m-%s-%skt-t%s%s.png'%(env,f(kt),ts,('-'+ang) if ang else '')
                c+=('<a href="%s"><img src="%s" width=150 title="t+%ss"></a>'%(n,n,ts)) if os.path.exists(os.path.join(out,n)) else '<span>-</span>'
            cells+='<td>%s</td>'%c
        rows.append('<tr><th>%s kt<br><small>%s</small><br>%s</th>%s</tr>'%(f(kt),html.escape(', '.join(parts[kt])) if not ang else '',ang or 'wide',cells))
open(os.path.join(out,'index.html'),'w').write('<meta charset=utf-8><title>BDNukes blast matrix</title><style>body{background:#111;color:#ddd;font:14px sans-serif}th{text-align:left;width:160px;vertical-align:top}td{padding:3px}</style><h1>Every yield: blast, +5 s, +30 s, +60 s, +90 s</h1><table><tr><th></th><th>Air</th><th>Land</th><th>Water</th></tr>%s</table>'%''.join(rows))
