import os, signal, subprocess
for p in os.listdir('/proc'):
 if not p.isdigit(): continue
 try:
  cmd=open('/proc/'+p+'/cmdline','rb').read().replace(b'\0',b' ')
  cwd=os.readlink('/proc/'+p+'/cwd')
  if cwd=='/home/hatch/workspace/terminal-server' and b'server.js' in cmd:
   os.kill(int(p),signal.SIGKILL)
 except (OSError,ProcessLookupError): pass
subprocess.run(['bash','/home/hatch/workspace/tunnel-apps/start-apps.sh'],check=True)
