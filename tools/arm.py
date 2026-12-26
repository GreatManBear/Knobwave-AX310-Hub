# a small ARM (v5) reader: arm.py file refs <text>|dis <from> <to>|calls <addr>
import sys,struct,re
b=open(sys.argv[1],'rb').read(); W=lambda a:struct.unpack_from('<I',b,a)[0]
R=['r0','r1','r2','r3','r4','r5','r6','r7','r8','r9','r10','r11','r12','sp','lr','pc']; C=['eq','ne','cs','cc','mi','pl','vs','vc','hi','ls','ge','lt','gt','le','','nv']
DP=['and','eor','sub','rsb','add','adc','sbc','rsc','tst','teq','cmp','cmn','orr','mov','bic','mvn']; SH=['lsl','lsr','asr','ror']
def text(a):
    if not 0<=a<len(b): return ''
    e=b.find(b'\0',a,a+90); s=b[a:e] if e>a+2 else b''; return ' "'+s.decode('latin1').replace('\n','\\n')+'"' if s and all(32<=c<127 or c in(10,13) for c in s) else ''
def sh(i):
    r=R[i&15]; t=SH[i>>5&3]
    if i&16: return f'{r},{t} {R[i>>8&15]}'
    n=i>>7&31; return r if n==0 and t=='lsl' else f'{r},{t} #{n or 32}'
def rl(m): return '{'+','.join(R[k] for k in range(16) if m>>k&1)+'}'
def dis(a):
    i=W(a); c=C[i>>28]; n,d=R[i>>16&15],R[i>>12&15]; k=i>>25&7
    if i>>28==15: return f'.word {i:08x}'
    if k==5:
        o=i&0xffffff; o=(o-(1<<24) if o>>23 else o)*4+a+8; return f'{"bl" if i>>24&1 else "b"}{c} {o:x}'
    if (i&0x0ffffff0)==0x012fff10: return f'bx{c} {R[i&15]}'
    if (i&0x0fc000f0)==0x90: return f'{"mla" if i>>21&1 else "mul"}{c} {n},{R[i&15]},{R[i>>8&15]}'+(f',{d}' if i>>21&1 else '')
    if (i&0x0f8000f0)==0x00800090: return f'{["umull","umlal","smull","smlal"][i>>21&3]}{c} {d},{n},{R[i&15]},{R[i>>8&15]}'
    if k==0 and i&0x90==0x90 and i>>5&3:
        t={1:'h',2:'sb',3:'sh'}[i>>5&3]; L='ldr' if i>>20&1 else 'str'; o=f'#{"" if i>>23&1 else "-"}{(i>>4&0xf0|i&15):#x}' if i>>22&1 else ('' if i>>23&1 else '-')+R[i&15]
        return f'{L}{c}{t} {d},[{n},{o}]' if i>>24&1 else f'{L}{c}{t} {d},[{n}],{o}'
    if k in(0,1):
        op=i>>21&15; s=i>>20&1
        if 8<=op<=11 and not s: return f'mrs/msr {i:08x}'
        if k: v=i&255; r=(i>>8&15)*2; v=(v>>r|v<<(32-r))&0xffffffff if r else v; o=f'#{v:#x}'
        else: o=sh(i)
        if op in(13,15): return f'{DP[op]}{c}{"s" if s else ""} {d},{o}'
        if 8<=op<=11: return f'{DP[op]}{c} {n},{o}'
        x=''
        if k and n=='pc' and op in(2,4): t=a+8+(v if op==4 else -v); x=f' ; ={t:x}{text(t)}'
        return f'{DP[op]}{c}{"s" if s else ""} {d},{n},{o}{x}'
    if k in(2,3):
        L='ldr' if i>>20&1 else 'str'; B='b' if i>>22&1 else ''; sg='' if i>>23&1 else '-'; o=f'#{sg}{i&0xfff:#x}' if k==2 else sg+sh(i); x=''
        if k==2 and n=='pc': t=a+8+(i&0xfff)*(1 if i>>23&1 else -1); x=f' ; ={W(t):x}{text(W(t))}' if t+4<=len(b) else ''
        return f'{L}{c}{B} {d},[{n},{o}]{"!" if i>>21&1 else ""}{x}' if i>>24&1 else f'{L}{c}{B} {d},[{n}],{o}'
    if k==4: return f'{"ldm" if i>>20&1 else "stm"}{["da","ia","db","ib"][i>>23&3]}{c} {n}{"!" if i>>21&1 else ""},{rl(i&0xffff)}'
    return f'.word {i:08x}'
m=sys.argv[2]
if m=='refs':
    for t in sys.argv[3:]:
        for q in re.finditer(re.escape(t.encode()),b):
            p=q.start()
            while p>0 and b[p-1] not in(0,): p-=1
            p=p+3&~3 if p&3 else p
            r=[a for a in range(0,len(b)-3,4) if (W(a)>>25&7)==1 and (W(a)>>16&15)==15 and (W(a)>>21&15) in(2,4) and f'={p:x}' in dis(a)]+[a for a in range(0,len(b)-3,4) if W(a)==p]
            print(t,hex(p),[hex(x) for x in r])
if m=='dis':
    for a in range(int(sys.argv[3],16),int(sys.argv[4],16),4): print(f'{a:x}: {dis(a)}')
if m=='calls':
    t=int(sys.argv[3],16); print([hex(a) for a in range(0,len(b)-3,4) if re.fullmatch(rf'bl?\w* {t:x}',dis(a))])
