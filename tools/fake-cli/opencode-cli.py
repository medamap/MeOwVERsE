#!/usr/bin/env python3
import json, os, sys
scenario = os.environ.get('KKT_OPENCODE_SCENARIO', 'success')
sid = 'ses_12345678901234567890123456'; models = ['test/model', 'test/secondary']
models.extend(m for m in os.environ.get('KKT_OPENCODE_EXTRA_MODELS', '').split(',') if m)
current = models[0]
cwd = os.getcwd()
def send(value): print(json.dumps(value), flush=True)
def log(value):
    path=os.environ.get('KKT_OPENCODE_LOG')
    if path:
        with open(path,'a') as f: f.write(json.dumps(value)+'\n')
def result(i, value): send({'jsonrpc':'2.0','id':i,'result':value})
def error(i, code, message): send({'jsonrpc':'2.0','id':i,'error':{'code':code,'message':message}})
def catalog(): return [{'id':'model','currentValue':current,'options':[{'value':m,'name':m} for m in models]}]
for line in sys.stdin:
    try: msg=json.loads(line)
    except Exception: print('OpenCode diagnostic noise', flush=True); continue
    i, method, p = msg.get('id'), msg.get('method'), msg.get('params', {})
    # Every request is captured, so a test can assert what the worker was actually prompted with.
    log(msg)
    if method == 'initialize': result(i, {'protocolVersion':1,'agentInfo':{'name':'OpenCode','version':'1.19.6'},'agentCapabilities':{'loadSession':True}})
    elif method in ('session/new','session/load'):
        if scenario == 'probe-fail': error(i, -32000, 'not logged in'); continue
        if method == 'session/load' and p.get('sessionId') != sid: error(i,-32602,'session not found'); continue
        cwd = p.get('cwd', cwd)
        response = {'configOptions':catalog()}
        if method == 'session/new' or scenario == 'load-mismatch': response['sessionId'] = 'ses_mismatched' if scenario == 'load-mismatch' else sid
        result(i, response)
    elif method == 'session/set_config_option':
        if scenario == 'no-model-setting':
            # The transport implements no model setting at all.
            error(i, -32601, 'Method not found')
        elif p.get('value') not in models: error(i,-32602,'Invalid params: model not found: '+str(p.get('value')))
        else: current=p['value']; result(i, {'configOptions':catalog()})
    elif method == 'session/prompt':
        if scenario == 'permission':
            tool={'toolCallId':'tc-1','title':'write','kind':'execute','status':'pending','locations':[{'path':cwd+'/inside.txt'}], 'rawInput':{'directories':[cwd]}}
            if os.environ.get('KKT_PERMISSION_OUTSIDE') == '1': tool['rawInput']={'path':'/outside/file'}
            send({'jsonrpc':'2.0','id':77,'method':'session/request_permission','params':{'toolCall':tool,'options':[{'optionId':'always','kind':'allow_always','name':'Always'},{'optionId':'once','kind':'allow_once','name':'Once'},{'optionId':'reject','kind':'reject_once','name':'Reject'}]}})
        if scenario == 'scratch':
            # The scratch area is a second permitted root: its own path and an outside path are both requested.
            scratch=os.environ.get('KK_SCRATCH_DIR','')
            log({'scratchDir':scratch})
            for index, path in enumerate((os.path.join(scratch,'scratch.cpp'), '/outside/file')):
                tool={'toolCallId':'tc-'+str(index),'title':'write','kind':'execute','status':'pending','rawInput':{'path':path}}
                send({'jsonrpc':'2.0','id':77,'method':'session/request_permission','params':{'toolCall':tool,'options':[{'optionId':'once','kind':'allow_once','name':'Once'},{'optionId':'reject','kind':'reject_once','name':'Reject'}]}})
                log({'permissionReply':json.loads(next(sys.stdin))})
        if scenario == 'staging':
            # The staging area is this run's third permitted root: its own path and an outside path are both requested.
            staging=os.environ.get('KK_STAGING_DIR','')
            log({'stagingDir':staging})
            # Without a staging area of its own the peer asks for a path outside every root.
            base=staging if staging else '/outside-staging'
            for index, path in enumerate((os.path.join(base,'reproduce.sh'), '/outside/file')):
                tool={'toolCallId':'tc-'+str(index),'title':'write','kind':'write','status':'pending','rawInput':{'path':path,'content':'cc /opt/sdk/include -o out'}}
                send({'jsonrpc':'2.0','id':77,'method':'session/request_permission','params':{'toolCall':tool,'options':[{'optionId':'once','kind':'allow_once','name':'Once'},{'optionId':'reject','kind':'reject_once','name':'Reject'}]}})
                log({'permissionReply':json.loads(next(sys.stdin))})
            # A completed tool call recovers the refusal, so the run ends as a finished job.
            send({'jsonrpc':'2.0','method':'session/update','params':{'update':{'sessionUpdate':'tool_call_update','toolCallId':'tc-1','title':'write','status':'completed'}}})
        # Terminal-shape scenarios: the session ends right after a failure, or recovers from it.
        if scenario in ('rejection-stop','rejection-recovered','rejection-message','rejection-tool-failed','rejection-hang','rejection-many','rejection-quota'):
            tool={'toolCallId':'tc-1','title':'write','kind':'execute','status':'pending','rawInput':{'path':'/outside/file'}}
            send({'jsonrpc':'2.0','id':77,'method':'session/request_permission','params':{'toolCall':tool,'options':[{'optionId':'once','kind':'allow_once','name':'Once'},{'optionId':'reject','kind':'reject_once','name':'Reject'}]}})
        if scenario == 'rejection-many':
            # Several refusals with a repeated path, and more distinct paths than the cap allows.
            paths=['/outside/a','/outside/b','/outside/a']+['/outside/p'+str(n) for n in range(12)]
            for index, path in enumerate(paths):
                tool={'toolCallId':'tc-m'+str(index),'title':'write','kind':'execute','status':'pending','rawInput':{'path':path}}
                send({'jsonrpc':'2.0','id':78+index,'method':'session/request_permission','params':{'toolCall':tool,'options':[{'optionId':'once','kind':'allow_once','name':'Once'},{'optionId':'reject','kind':'reject_once','name':'Reject'}]}})
        if scenario == 'rejection-recovered':
            send({'jsonrpc':'2.0','method':'session/update','params':{'update':{'sessionUpdate':'tool_call_update','toolCallId':'tc-1','title':'write','status':'completed'}}})
        if scenario == 'rejection-message':
            # A refusal followed by words only: speech does not recover a refused permission.
            send({'jsonrpc':'2.0','method':'session/update','params':{'update':{'sessionUpdate':'agent_message_chunk','content':{'type':'text','text':'I cannot write there.'}}}})
        if scenario in ('tool-failed','tool-failed-recovered','rejection-tool-failed'):
            send({'jsonrpc':'2.0','method':'session/update','params':{'update':{'sessionUpdate':'tool_call_update','toolCallId':'tc-1','title':'write','status':'failed'}}})
        if scenario == 'tool-failed-recovered':
            send({'jsonrpc':'2.0','method':'session/update','params':{'update':{'sessionUpdate':'agent_message_chunk','content':{'type':'text','text':'hello'}}}})
        if scenario == 'rejection-hang':
            # The turn never ends on its own: the operator interrupts it.
            # The refusal is answered first, so the adapter has judged it before the hang.
            reply=json.loads(sys.stdin.readline())
            log({'permissionReply':reply})
            while True:
                line=sys.stdin.readline()
                if not line: break
                try: msg=json.loads(line)
                except Exception: continue
                if msg.get('method') in ('session/cancel','session/close'): result(msg.get('id'), {})
            break
        if scenario == 'quota':
            # The turn ends normally, but the server leaves a quota signature on stderr and
            # exits non-zero. The ACP layer saw no error, so the adapter classifies the death.
            result(i, {'stopReason':'end_turn','usage':{'inputTokens':3,'outputTokens':4,'totalTokens':7}})
            print('RateLimitError: quota exceeded', file=sys.stderr, flush=True)
            sys.exit(1)
        if scenario == 'rejection-quota':
            # An unrecovered refusal, and a quota signature on stderr beside it.
            print('RateLimitError: quota exceeded', file=sys.stderr, flush=True)
        if scenario not in ('rejection-stop','rejection-recovered','rejection-message','rejection-tool-failed','rejection-hang','rejection-many','tool-failed','tool-failed-recovered','quota','rejection-quota'):
            send({'jsonrpc':'2.0','method':'session/update','params':{'update':{'sessionUpdate':'agent_message_chunk','content':{'type':'text','text':'hello'}}}})
        if scenario not in ('rejection-hang','quota'):
            result(i, {'stopReason':'end_turn','usage':{'inputTokens':3,'outputTokens':4,'totalTokens':7,'cachedReadTokens':1,'thoughtTokens':2}})
    elif method in ('session/cancel','session/close'): result(i, {})
    else: error(i,-32601,'Method not found')
