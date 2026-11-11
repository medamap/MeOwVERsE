#!/usr/bin/env python3
"""Deterministic OpenCode wire fixture; never invokes a model or reads credentials."""
import json
import os
import sys
import time

args = sys.argv[1:]
scenario = os.environ.get('KKT_OPENCODE_SCENARIO', 'success')
sid = 'ses_12345678901234567890123456'

def emit(value):
    print(json.dumps(value), flush=True)

def fail(message):
    print(message, file=sys.stderr, flush=True)
    sys.exit(1)

if args == ['--version']:
    print('1.19.5')
elif args == ['providers', 'list']:
    if scenario == 'auth-error':
        fail('Not logged in')
    print('● OpenCode Go \x1b[90mapi\x1b[0m')
elif args == ['models']:
    if scenario == 'malformed-probe':
        print('{}')
    else:
        print('plugin initialization message', file=sys.stderr)
        print('test/model\ntest/secondary')
else:
    # stdin must already be EOF; this intentionally blocks if the transport leaves it open.
    assert sys.stdin.read() == ''
    emit({'args': args, 'cwd': os.getcwd()})
    messages = {
        'auth-error': 'Not logged in',
        'quota-exceeded': "rate limit exceeded",
        'context-exceeded': 'context_length_exceeded',
        'model-unavailable': "ProviderModelNotFoundError: model not found",
        'network-error': 'fetch failed',
        'sandbox-error': 'Operation not permitted (os error 1)',
        'unknown-crash': 'unexpected crash',
    }
    if scenario in messages:
        fail(messages[scenario])
    if 'nonexistent-model' in args:
        fail(messages['model-unavailable'])
    if scenario == 'pending':
        while True:
            time.sleep(1)
    if scenario == 'no-session-id':
        print('plain text ' + sid)
        emit({'type': 'text', 'part': {'sessionID': sid}})
    else:
        if scenario == 'garbled-session-id':
            sid = 'invalid'
        elif scenario == 'different-session':
            sid = 'ses_abcdefghijklmnopqrstuvwxyz'
        emit({'type': 'step_start', 'sessionID': sid})
    if scenario == 'interruptible':
        while True:
            time.sleep(1)
    if scenario == 'dual-stream':
        for i in range(3000):
            print('stdout ' + str(i))
            print('stderr ' + str(i), file=sys.stderr)
    if scenario == 'conflicting-session':
        emit({'type': 'text', 'sessionID': 'ses_abcdefghijklmnopqrstuvwxyz'})
    if scenario == 'event-error':
        emit({'type': 'error', 'error': {'name': 'ContextOverflowError', 'data': {'message': 'context_length_exceeded'}}})
    if scenario == 'late-failure':
        fail('fetch failed')
