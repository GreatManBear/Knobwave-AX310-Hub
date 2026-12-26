"""Installs, updates and removes Knobwave in a test folder under its own name, next to a real installation.
Usage: python installer.py <Knobwave-Setup.exe>"""
import subprocess as sp, os, time, winreg, pathlib, shutil
import sys, tempfile
S=tempfile.mkdtemp(prefix='knobwave '); T=S+r'\inst test'; D=S+r'\inst.dir'; setup=os.path.abspath(sys.argv[1])
for x in (T,D): shutil.rmtree(x,ignore_errors=True)
os.makedirs(D); env=dict(os.environ,AX310_DIR=D); ok=[0,0]
def check(n,c): ok[not c]+=1; print('PASS' if c else 'FAIL',n)
def val(k,n):
    try: return winreg.QueryValueEx(winreg.OpenKey(winreg.HKEY_CURRENT_USER,k),n)[0]
    except OSError: return None
Run=r'Software\Microsoft\Windows\CurrentVersion\Run'; Un=r'Software\Microsoft\Windows\CurrentVersion\Uninstall\Knobwave'
menu=pathlib.Path(os.environ['APPDATA'])/r'Microsoft\Windows\Start Menu\Programs'; link=menu/'Knobwave - AX310 Hub test.lnk'
real=lambda:(val(Run,'Knobwave'),val(Un,'InstallLocation'),(menu/'Knobwave - AX310 Hub.lnk').exists()); before=real()
def go(*a): t=time.time(); r=sp.run([setup,'/quiet','/nostart','/dir='+T,*a],env=env,timeout=50).returncode; print(f'  {time.time()-t:.1f} s'); return r
p=pathlib.Path(T); check('installs',go()==0 and (p/'Knobwave.exe').exists() and (p/'chrome-extension/manifest.json').exists())
check('starts with Windows',val(Run,'Knobwave test')==f'"{T}\\Knobwave.exe"'); check('Start menu',link.exists()); check('Installed apps',val(Un+' test','DisplayVersion')==__import__('re').search(r'<Version>(.+?)<',open(pathlib.Path(__file__).resolve().parent.parent/'src/Knobwave.csproj',encoding='utf-8-sig').read())[1] and '--remove' in val(Un+' test','UninstallString'))
r=sp.run([T+r'\Knobwave.exe','--shots',S+r'\inst.shots'],env=dict(env,AX310_TEST='smoke'),timeout=55); check('the installed copy runs',pathlib.Path(S+r'\inst.shots\smoke.txt').read_text()=='PASS')
(p/'mine.txt').write_text('keep'); (p/'gone.dll').write_text('x'); l=p/'installed.txt'; l.write_text(l.read_text()+'gone.dll\n')
check('updates, without autostart',go('/noautostart')==0 and val(Run,'Knobwave test') is None and not (p/'gone.dll').exists() and (p/'mine.txt').exists())
o=S+r'\inst other'; os.makedirs(o,exist_ok=True); open(o+r'\a.txt','w').write('x'); check('refuses a folder with other files',sp.run([setup,'/quiet','/nostart','/dir='+o],env=env).returncode==1 and os.listdir(o)==['a.txt'])
check('removes',sp.run([T+r'\Knobwave.exe','--remove','quiet'],env=env).returncode==0); time.sleep(8)
left=[str(x.relative_to(p)) for x in p.rglob('*')] if p.exists() else []; check(f'only what it put there: {left[:5]}',left==['mine.txt']); check('entries gone',val(Un+' test','DisplayName') is None and not link.exists())
check('the real install was not touched',real()==before); print(ok)
shutil.rmtree(S,ignore_errors=True); sys.exit(1 if ok[1] else 0)
