#!/usr/bin/env python3
"""Deterministic Codex wire fixture; never invokes a model or reads credentials."""
import json
import os
import sys
import time

args = sys.argv[1:]
scenario = os.environ.get('KKT_CODEX_SCENARIO', 'success')
sid = '11111111-2222-4333-8444-555555555555'

def emit(value):
    print(json.dumps(value), flush=True)

def fail(message):
    print(message, file=sys.stderr, flush=True)
    sys.exit(1)

if args == ['--version']:
    print('codex-cli 0.167.0')
elif args == ['login', 'status']:
    if scenario == 'auth-error':
        fail('Not logged in')
    print('Logged in using ChatGPT', file=sys.stderr)
elif args == ['debug', 'models']:
    if scenario == 'malformed-probe':
        print('{}')
    else:
        emit({'models': [{'slug': 'fake-model'}, {'slug': 'fake-model-secondary'}]})
else:
    # stdin must already be EOF; this intentionally blocks if the transport leaves it open.
    assert sys.stdin.read() == ''
    emit({'args': args, 'cwd': os.getcwd()})
    messages = {
        'auth-error': 'Not logged in',
        'quota-exceeded': "You've hit your usage limit",
        'context-exceeded': 'context_length_exceeded',
        'model-unavailable': "The 'missing' model is not supported when using Codex with a ChatGPT account.",
        'network-error': 'stream disconnected before completion',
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
        emit({'type': 'item.completed', 'thread_id': sid})
    else:
        if scenario == 'garbled-session-id':
            sid = 'invalid'
        elif scenario == 'different-session':
            sid = 'aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee'
        emit({'type': 'thread.started', 'thread_id': sid})
    if scenario == 'interruptible':
        while True:
            time.sleep(1)
    if scenario == 'dual-stream':
        for i in range(3000):
            print('stdout ' + str(i))
            print('stderr ' + str(i), file=sys.stderr)
    if scenario == 'late-failure':
        fail('stream disconnected before completion')
    if scenario == 'quota-after-start':
        # The run fails with a usage-limit signature after the session ID was captured.
        fail("You've hit your usage limit")
