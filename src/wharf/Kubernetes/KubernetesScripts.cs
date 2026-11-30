namespace Wharf.Kubernetes;

internal static class KubernetesScripts
{
    public const string Reaper = """
        import os, signal, time
        signal.signal(signal.SIGTERM, lambda *_: exit(0))
        while True:
            try:
                while os.waitpid(-1, os.WNOHANG)[0] > 0: pass
            except ChildProcessError: pass
            time.sleep(.05)
        """;

    public const string Bootstrap = """
        set -euo pipefail
        mkdir -p /app /workspace /home/wharf /logs/agent /logs/verifier /logs/artifacts /tests /opt/wharf/control
        chmod 700 /opt/wharf/control
        apt-get update
        DEBIAN_FRONTEND=noninteractive apt-get install -y ca-certificates wget util-linux
        wget -q https://packages.microsoft.com/config/debian/12/packages-microsoft-prod.deb -O /opt/wharf/packages-microsoft-prod.deb
        dpkg -i /opt/wharf/packages-microsoft-prod.deb
        rm /opt/wharf/packages-microsoft-prod.deb
        apt-get update
        DEBIAN_FRONTEND=noninteractive apt-get install -y dotnet-sdk-10.0
        """;

    public const string InitializeGit = """
        set -euo pipefail
        cd /app
        dotnet restore smoke-dotnet.csproj
        git init -q
        git add -A
        GIT_AUTHOR_DATE="2024-01-01T00:00:00Z" GIT_COMMITTER_DATE="2024-01-01T00:00:00Z" \
            git -c user.name="deepswe" -c user.email="deepswe@local" -c commit.gpgsign=false commit -q -m "Initial commit"
        git config core.hooksPath /dev/null
        cp -a /app/. /workspace/
        chown -R 1000:1000 /app /workspace /home/wharf /logs /tests
        chown 0:0 /logs /logs/agent /logs/verifier
        chmod 1777 /logs /logs/agent /logs/verifier
        """;

    public const string Identity = """
        import os
        s = dict(line.split(':', 1) for line in open('/proc/self/status') if ':' in line)
        assert os.getuid() == 1000 and os.getgid() == 1000 and os.getgroups() == []
        assert int(s['CapEff'].strip(), 16) == 0 and s['NoNewPrivs'].strip() == '1'
        print('uid=1000 gid=1000 groups=[] CapEff=0 NoNewPrivs=1')
        """;

    public const string Stop = """
        import os, signal, time
        handles={}
        for _ in range(100):
            running=False
            for name in os.listdir('/proc'):
                if not name.isdigit(): continue
                try:
                    with open('/proc/'+name+'/status') as f: lines=f.readlines()
                    if not any(x.startswith('Uid:') and x.split()[1]=='1000' for x in lines): continue
                    if name not in handles:
                        fd=os.pidfd_open(int(name))
                        signal.pidfd_send_signal(fd, signal.SIGSTOP)
                        handles[name]=fd
                        running=True
                    if not any(x.startswith('State:') and x.split()[1] in ('T','t','Z') for x in lines): running=True
                except (ProcessLookupError,FileNotFoundError): pass
            if not running: break
            time.sleep(.01)
        else: raise RuntimeError('UID1000 process set did not freeze')
        for fd in handles.values():
            try: signal.pidfd_send_signal(fd, signal.SIGKILL)
            except ProcessLookupError: pass
            finally: os.close(fd)
        for _ in range(100):
            live=[]
            for name in os.listdir('/proc'):
                if not name.isdigit(): continue
                try:
                    text=open('/proc/'+name+'/status').read()
                    if any(x.startswith('Uid:') and x.split()[1]=='1000' for x in text.splitlines()):
                        zombie = any(x.startswith('State:') and x.split()[1]=='Z' for x in text.splitlines())
                        orphan = any(x.startswith('PPid:') and x.split()[1]=='1' for x in text.splitlines())
                        if not zombie or orphan: live.append(name)
                except FileNotFoundError: pass
            if not live: break
            time.sleep(.05)
        else: raise RuntimeError('UID1000 process set did not reap')
        """;

    public const string Launcher = """
        import os, sys, json, time, subprocess, signal
        payload=json.load(sys.stdin)
        child=os.fork()
        if child:
            print('started', flush=True)
            sys.exit(0)
        os.setsid()
        null=os.open('/dev/null', os.O_RDWR)
        for fd in (0,1,2): os.dup2(null,fd)
        env={'PATH':payload['path']+':'+os.environ['PATH'], 'HOME':'/home/wharf',
             'XDG_CACHE_HOME':'/home/wharf/.cache','NPM_CONFIG_MANAGE_PACKAGE_MANAGER_VERSIONS':'false'}
        env.update(payload['environment'])
        auth='/home/wharf/.codex/auth.json'
        if payload['cli']=='codex' and 'WHARF_CODEX_AUTH_JSON' in env:
            os.makedirs('/home/wharf/.codex', mode=0o700, exist_ok=True)
            os.chown('/home/wharf/.codex',1000,1000)
            fd=os.open(auth,os.O_WRONLY|os.O_CREAT|os.O_TRUNC,0o600)
            os.write(fd,env.pop('WHARF_CODEX_AUTH_JSON').encode())
            os.fchown(fd,1000,1000)
            os.close(fd)
            env.pop('OPENAI_API_KEY',None); env.pop('CODEX_API_KEY',None)
        start=time.monotonic()
        timedout=False
        code=1
        duration=0
        folder=payload['logs']
        try:
            with open(folder+'/stdout.log','wb') as out, open(folder+'/stderr.log','wb') as err:
                p=subprocess.Popen(['setpriv','--reuid=1000','--regid=1000','--clear-groups',
                    '--no-new-privs','--bounding-set=-all','--']+payload['arguments'],
                    cwd=payload['cwd'],env=env,stdout=out,stderr=err,start_new_session=True)
                while p.poll() is None:
                    if time.monotonic()-start > payload['timeout'] or os.path.exists('/opt/wharf/control/stop'):
                        timedout=time.monotonic()-start > payload['timeout']
                        break
                    time.sleep(.1)
                duration=int((time.monotonic()-start)*1000)
                subprocess.run(['python3','/opt/wharf/stop.py'],check=True)
                code=p.wait()
                if code<0: code=128-code
        finally:
            if os.path.exists(auth): os.unlink(auth)
            value={'exitCode':code,'timedOut':timedout,'durationMilliseconds':duration}
            with open('/opt/wharf/control/command.json.pending','w') as f: json.dump(value,f)
            os.replace('/opt/wharf/control/command.json.pending','/opt/wharf/control/command.json')
        """;

    public const string Probe = """
        import socket, sys, errno
        try:
            with socket.create_connection((sys.argv[1],18080),timeout=1): pass
            print('connected')
        except OSError as e:
            if e.errno not in (errno.ECONNREFUSED, errno.ETIMEDOUT, errno.EHOSTUNREACH, errno.ENETUNREACH) and not isinstance(e,TimeoutError): raise
            print('denied')
        """;

    public const string Endpoint = """
        import socket,signal,sys
        signal.signal(signal.SIGTERM,lambda *_: sys.exit(0))
        s=socket.socket()
        s.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1)
        s.bind(('0.0.0.0',18080)); s.listen()
        while True:
            c,_=s.accept(); c.close()
        """;
}
