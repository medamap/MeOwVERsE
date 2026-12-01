#!/usr/bin/env python3
"""Scripted ACP peer; each request/reply is captured for contract assertions."""
import json
import os
import sys
import time

scenario = os.environ.get('KKT_AGY_SCENARIO', 'success')
log_path = os.environ['KKT_AGY_LOG']
current_model = os.environ.get('KKT_AGY_CURRENT_MODEL', 'model-a')
if '--version' in sys.argv:
    print('agy 1.5.12-fake')
    sys.exit(0)


def log(value):
    with open(log_path, 'a') as f:
        f.write(json.dumps(value) + '\n')


def send(value):
    print(json.dumps(dict(jsonrpc='2.0', **value)), flush=True)


def update(value):
    send(dict(method='session/update', params=dict(sessionId='opaque-session', update=value)))


def reply(req, result):
    send(dict(id=req['id'], result=result))


def error(req, message):
    send(dict(id=req['id'], error=dict(code=-32000, message=message)))


def catalog(current=None):
    return dict(currentModelId=current or current_model,
                availableModels=[dict(modelId=m, name=m) for m in ('model-a', 'model-b')])


log(dict(args=sys.argv[1:], cwd=os.getcwd()))
for line in sys.stdin:
    req = json.loads(line)
    log(req)
    method = req.get('method')
    if method == 'initialize':
        if scenario == 'pending':
            time.sleep(60)
        reply(req, dict(protocolVersion=1))
    elif method in ('session/new', 'session/load'):
        if scenario == 'auth':
            error(req, 'Authentication required: please sign in')
        elif scenario == 'load-auth' and method == 'session/load':
            error(req, 'Authentication required: please sign in')
        elif scenario == 'load-error' and method == 'session/load':
            error(req, 'Session not found')
        else:
            if method == 'session/load':
                update(dict(sessionUpdate='agent_message_chunk', content=dict(type='text', text='replay\n')))
            cat = catalog()
            result = dict(sessionId='' if scenario == 'no-id' else 'opaque-session', models=cat)
            if scenario == 'top-level-models':
                result.pop('models')
                result.update(cat)
            elif scenario == 'missing-current-model':
                cat.pop('currentModelId')
            elif scenario == 'missing-available-models':
                cat.pop('availableModels')
            elif scenario == 'invalid-model-id':
                cat['availableModels'][0]['modelId'] = ''
            reply(req, result)
    elif method == 'session/set_model':
        if scenario == 'model-error':
            error(req, 'Model selection unsupported')
        elif scenario == 'no-model-setting':
            # The transport implements no model setting at all.
            send(dict(id=req['id'], error=dict(code=-32601, message='Method not found')))
        else:
            if scenario != 'set-model-noop':
                current_model = req.get('params', {}).get('modelId', current_model)
            reply(req, dict())
    elif method == 'session/prompt':
        if scenario == 'interruptible':
            # Keep reading so cancellation notifications are captured.
            continue
        if scenario == 'auth-stderr':
            # The server dies with an authentication signature on stderr and never answers.
            print('Authentication required', file=sys.stderr, flush=True)
            sys.exit(1)
        if scenario == 'gated':
            while not os.path.exists(log_path + '.release'):
                time.sleep(0.01)
        if scenario == 'permissions':
            for i, path in enumerate((os.path.join(os.getcwd(), 'inside.txt'), '/outside-secret/file')):
                send(dict(id='permission-' + str(i), method='session/request_permission', params=dict(
                    toolCall=dict(title='write-' + str(i), kind='write', rawInput=dict(path=path)),
                    options=[dict(optionId='allow-id', kind='allow_once'), dict(optionId='reject-id', kind='reject_once')])))
                log(dict(permissionReply=json.loads(next(sys.stdin))))
            send(dict(id='unsupported', method='terminal/create', params={}))
            log(dict(unsupportedReply=json.loads(next(sys.stdin))))
        if scenario == 'scratch':
            # The scratch area is a second permitted root: its own path and an outside path are both requested.
            scratch = os.environ.get('KK_SCRATCH_DIR', '')
            log(dict(scratchDir=scratch))
            for i, path in enumerate((os.path.join(scratch, 'scratch.cpp'), '/outside-secret/file')):
                send(dict(id='permission-' + str(i), method='session/request_permission', params=dict(
                    toolCall=dict(title='write-' + str(i), kind='write', rawInput=dict(path=path)),
                    options=[dict(optionId='allow-id', kind='allow_once'), dict(optionId='reject-id', kind='reject_once')])))
                log(dict(permissionReply=json.loads(next(sys.stdin))))
        if scenario == 'staging':
            # The staging area is this run's third permitted root. A script that mentions paths
            # outside every root is allowed when it is written into the staging area.
            staging = os.environ.get('KK_STAGING_DIR', '')
            # A run without a staging area carries none: nothing is recorded.
            if staging: log(dict(stagingDir=staging))
            # Without a staging area of its own the peer asks for a path outside every root.
            base = staging if staging else '/outside-staging'
            content = '#!/bin/sh\ncc /usr/local/opt/llvm/bin/clang /opt/sdk/include -o build/out\n'
            sibling = os.path.join(os.path.dirname(base), 'OTHER-TICKET')
            calls = [
                ('write-staging', dict(kind='write', rawInput=dict(path=os.path.join(base, 'reproduce.sh'), content=content))),
                ('write-sibling-staging', dict(kind='write', rawInput=dict(path=os.path.join(sibling, 'other.sh'), content=content))),
                ('write-outside', dict(kind='write', rawInput=dict(path='/outside-secret/file', content=content))),
            ]
            for i, (title, tool) in enumerate(calls):
                send(dict(id='permission-' + str(i), method='session/request_permission', params=dict(
                    toolCall=dict(title=title, **tool),
                    options=[dict(optionId='allow-id', kind='allow_once'), dict(optionId='reject-id', kind='reject_once')])))
                answer = json.loads(next(sys.stdin))
                log(dict(permissionReply=answer))
                # The write proceeds only when the request was granted: the reply names the
                # selected option, and only an allow option grants the write.
                outcome = answer.get('result', {}).get('outcome', {})
                if outcome.get('outcome') == 'selected' and str(outcome.get('optionId', '')).startswith('allow'):
                    target = tool['rawInput']['path']
                    os.makedirs(os.path.dirname(target), exist_ok=True)
                    with open(target, 'w') as handle:
                        handle.write(tool['rawInput']['content'])
                    log(dict(writtenFile=target))
        if scenario == 'execute':
            # A command is the action: the paths it names are the paths it touches.
            staging = os.environ.get('KK_STAGING_DIR', '')
            base = staging if staging else '/outside-staging'
            calls = [
                ('execute-outside', dict(kind='execute', rawInput=dict(command='cc /opt/sdk/include/thing.c -o out'))),
                ('execute-inside', dict(kind='execute', rawInput=dict(command='cc ' + os.path.join(os.getcwd(), 'thing.c') + ' -o out'))),
                ('execute-staging', dict(kind='execute', rawInput=dict(command='cc ' + os.path.join(base, 'thing.c') + ' -o out'))),
            ]
            for i, (title, tool) in enumerate(calls):
                send(dict(id='permission-' + str(i), method='session/request_permission', params=dict(
                    toolCall=dict(title=title, **tool),
                    options=[dict(optionId='allow-id', kind='allow_once'), dict(optionId='reject-id', kind='reject_once')])))
                log(dict(permissionReply=json.loads(next(sys.stdin))))
        if scenario == 'fallback':
            # No kind and no structured path: the policy judges every string it finds.
            for i, (title, tool) in enumerate([
                ('fallback-outside', dict(note='see /outside-secret/file for the details')),
                ('fallback-inside', dict(note='see ' + os.path.join(os.getcwd(), 'inside.txt') + ' for the details')),
            ]):
                send(dict(id='permission-' + str(i), method='session/request_permission', params=dict(
                    toolCall=dict(title=title, **tool),
                    options=[dict(optionId='allow-id', kind='allow_once'), dict(optionId='reject-id', kind='reject_once')])))
                log(dict(permissionReply=json.loads(next(sys.stdin))))
        update(dict(sessionUpdate='agent_message_chunk', content=dict(type='text', text='hello ')))
        update(dict(sessionUpdate='agent_message_chunk', content=dict(type='text', text='world\nlast')))
        update(dict(sessionUpdate='tool_call', title='write'))
        update(dict(sessionUpdate='tool_call_update', title='done'))
        print('server stderr', file=sys.stderr, flush=True)
        if scenario == 'prompt-error':
            error(req, 'Prompt failed')
        else:
            reason = scenario[5:] if scenario.startswith('stop-') else 'end_turn'
            reply(req, dict(stopReason=reason))
    elif method == 'session/close':
        reply(req, {})
        break
    elif method == 'session/cancel':
        break
