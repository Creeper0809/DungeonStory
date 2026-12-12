"""CPU-only request-lane checks for the R80 game bridge.

The native transport is replaced only at the HTTP boundary. These tests do not
exercise a model and do not make any narrative-quality claim.
"""
from concurrent.futures import ThreadPoolExecutor
from copy import deepcopy
import importlib.util
import json
from pathlib import Path
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from tempfile import TemporaryDirectory
import threading
import time
import unittest
from types import SimpleNamespace
from unittest.mock import patch

from jsonschema.exceptions import ValidationError


BRIDGE_PATH = Path(__file__).with_name('r80_game_bridge.py').resolve()
BRIDGE_SPEC = importlib.util.spec_from_file_location('current_tools_r80_game_bridge', BRIDGE_PATH)
bridge = importlib.util.module_from_spec(BRIDGE_SPEC)
BRIDGE_SPEC.loader.exec_module(bridge)


class RequestEngineTests(unittest.TestCase):
    @staticmethod
    def auxiliary_row(limit):
        bundle = Path(__file__).resolve().parents[2] / 'Assets/StreamingAssets/R80/DungeonStoryLlm'
        schema = json.loads((bundle / 'recipe/static-schemas.json').read_bytes())['schemas']['BubbleLine']
        wire = dict(max_tokens=limit, messages=[dict(role='user', content='작업을 마쳤다.')],
                    response_format=dict(json_schema=dict(schema=schema)))
        return dict(profile='BubbleLine', wire=wire, requestKey='test-request',
                    sourceWireSha256='sha256:' + bridge.hashlib.sha256(bridge.canonical(wire)).hexdigest())

    def test_auxiliary_respects_caller_limit_and_keeps_recipe_ceiling(self):
        module = SimpleNamespace(canonical=bridge.canonical)
        for requested, expected in [(64, 64), (256, 256), (384, 384), (1024, 1024), (2048, 1024)]:
            row = self.auxiliary_row(requested)
            before = deepcopy(row)
            with TemporaryDirectory() as directory:
                engine = SimpleNamespace(call=lambda messages, schema, transform, folder, stage, limit:
                    (stage, limit, deepcopy(schema)))
                stage, limit, schema = bridge.generate_auxiliary_request(module, engine, row, Path(directory))
            self.assertEqual((stage, limit), ('auxiliary', expected))
            self.assertEqual(schema, row['wire']['response_format']['json_schema']['schema'])
            self.assertEqual(row, before)
        for invalid in [None, True, 0, -1, 1.5, '256']:
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                bridge.generate_auxiliary_request(module, None, self.auxiliary_row(invalid), Path('.'))

    def test_auxiliary_native_limit_matches_kv_reservation_and_truncation_still_fails(self):
        budget = bridge.SharedContextBudget(12288)
        engine = bridge.Engine('http://127.0.0.1:1', 'test', 12288,
                               profile='BubbleLine', context_budget=budget)
        truncated = False
        def transport(path, body=None, timeout=45):
            if path == '/apply-template':
                return {'prompt': 'original public input'}, b'{}'
            if path == '/tokenize':
                return {'tokens': [1, 2, 3]}, b'{"tokens":[1,2,3]}'
            self.assertEqual(path, '/completion')
            self.assertEqual(body['n_predict'], 256)
            self.assertEqual(budget.used, 3 + 256 + 32)
            value = dict(content=json.dumps(dict(line='좋아.')), stop=True,
                         stop_type='limit' if truncated else 'eos', truncated=truncated, tokens=[1])
            return value, json.dumps(value).encode()
        engine.http = transport
        with TemporaryDirectory() as directory:
            good = Path(directory) / 'good'; good.mkdir()
            result = bridge.generate_auxiliary_request(SimpleNamespace(canonical=bridge.canonical),
                engine, self.auxiliary_row(256), good)
            self.assertEqual(result, dict(line='좋아.'))
            self.assertEqual(json.loads((good / 'auxiliary-shared-kv-admission.json').read_bytes())['reservedTokens'], 291)
            bad = Path(directory) / 'truncated'; bad.mkdir()
            truncated = True
            with self.assertRaises(ValueError):
                bridge.generate_auxiliary_request(SimpleNamespace(canonical=bridge.canonical),
                    engine, self.auxiliary_row(256), bad)
        self.assertEqual(budget.used, 0)

    def test_shared_context_rejects_oversized_demand_and_accepts_exact_capacity(self):
        budget = bridge.SharedContextBudget(12288)
        for invalid in (0, -1, 12289, True):
            with self.assertRaises(ValueError):
                with budget.acquire(invalid, lambda: None):
                    self.fail('Invalid shared context reservation was admitted')
        with budget.acquire(12288, lambda: None) as admission:
            self.assertEqual(admission['activeReservedTokens'], 12288)
        with budget.acquire(12288, lambda: None):
            pass

    def test_next_stage_covers_retained_prompt_until_native_replaces_it(self):
        budget = bridge.SharedContextBudget(12288)
        # Real failed transition: old trait selection -> shorter prose while
        # social and skill prompts occupy earlier native batch positions.
        with budget.acquire(7351, lambda: None, slot=3):
            pass
        attempted, entered = threading.Event(), threading.Event()
        def skill():
            with budget.acquire(5173, attempted.set, slot=2):
                entered.set()
        with ThreadPoolExecutor(max_workers=1) as jobs:
            with budget.acquire(5044, lambda: None, slot=3) as next_stage:
                self.assertEqual(next_stage['reservedTokens'], 7351)
                self.assertEqual(next_stage['requestTokens'], 5044)
                with budget.acquire(2014, lambda: None, slot=1):
                    waiting = jobs.submit(skill)
                    self.assertTrue(attempted.wait(2))
                    self.assertFalse(entered.is_set(), 'Old retained prompt was omitted from shared KV demand')
                self.assertFalse(entered.is_set(), '7351 + 5173 still exceeds the native capacity')
            waiting.result(timeout=2)
        # Successful replacement shrinks the next bound; the old large value
        # must not permanently serialize unrelated fitting requests.
        with budget.acquire(1000, lambda: None, slot=3) as smaller:
            self.assertEqual(smaller['reservedTokens'], 5044)
            with budget.acquire(5173, lambda: None, slot=2):
                self.assertEqual(budget.used, 10217)
        with budget.acquire(2000, lambda: None, slot=3) as growing:
            self.assertEqual(growing['reservedTokens'], 2000)

    def test_failed_transition_keeps_old_bound_across_request_engines(self):
        budget = bridge.SharedContextBudget(12288)
        base = bridge.Engine('http://127.0.0.1:1', 'key', 12288, context_budget=budget)
        first = base.for_request('AcquiredTraitModuleSelection', 4, lambda: True, slot=3)
        first.http = lambda *args, **kwargs: ({'content': 'ok'}, b'{}')
        first.complete(dict(n_predict=512), prompt_tokens=6807)
        second = base.for_request('AcquiredTraitModuleSelection', 4, lambda: True, slot=3)
        for failure in (bridge.InferenceTransportError('native failed'), ConnectionAbortedError('cancelled')):
            def failed(*args, **kwargs):
                self.assertEqual(budget.used, 7351)
                raise failure
            second.http = failed
            with self.assertRaises(type(failure)):
                second.complete(dict(n_predict=768), prompt_tokens=4244)
            self.assertEqual(budget.retained[3], 7351)
            self.assertEqual(budget.used, 0)
        second.http = first.http
        second.complete(dict(n_predict=768), prompt_tokens=4244)
        self.assertEqual(budget.retained[3], 5044)

    def test_larger_shared_pool_does_not_expand_individual_request_limit(self):
        budget = bridge.SharedContextBudget(16384)
        engine = bridge.Engine('http://127.0.0.1:1', 'key', 12288, context_budget=budget)
        with budget.acquire(7351, lambda: None, slot=3):
            with budget.acquire(5173, lambda: None, slot=2):
                with budget.acquire(2014, lambda: None, slot=1):
                    with budget.acquire(1570, lambda: None, slot=0):
                        self.assertEqual(budget.used, 16108)
        with patch.object(engine, 'http') as native:
            with self.assertRaises(ValueError):
                engine.complete(dict(n_predict=512), prompt_tokens=11745)
            native.assert_not_called()

    def test_shared_context_keeps_fitting_stages_parallel_and_defers_excess(self):
        budget = bridge.SharedContextBudget(12288)
        entered, attempted = threading.Event(), threading.Event()

        def waiting_stage():
            def connected():
                attempted.set()
            with budget.acquire(6000, connected) as admission:
                entered.set()
                return admission

        with ThreadPoolExecutor(max_workers=1) as jobs:
            with budget.acquire(7000, lambda: None):
                with budget.acquire(1000, lambda: None) as parallel:
                    self.assertEqual(parallel['activeReservedTokens'], 8000)
                    waiting = jobs.submit(waiting_stage)
                    self.assertTrue(attempted.wait(2))
                    self.assertFalse(entered.is_set(), 'Over-capacity prefill reached the native engine')
                self.assertFalse(entered.is_set(), '7000 + 6000 exceeds shared capacity')
            self.assertEqual(waiting.result(timeout=2)['reservedTokens'], 6000)
        self.assertTrue(entered.is_set())

    def test_shared_context_cancelled_waiter_does_not_block_following_requests(self):
        budget = bridge.SharedContextBudget(12288)
        checked, connected = threading.Event(), threading.Event()
        connected.set()

        def require_connected():
            checked.set()
            if not connected.is_set():
                raise ConnectionAbortedError('caller cancelled')

        def waiting_stage():
            with budget.acquire(12000, require_connected):
                self.fail('Cancelled blocked stage was admitted')

        with ThreadPoolExecutor(max_workers=1) as jobs:
            with budget.acquire(1000, lambda: None):
                waiting = jobs.submit(waiting_stage)
                self.assertTrue(checked.wait(2))
                connected.clear()
                with self.assertRaises(ConnectionAbortedError):
                    waiting.result(timeout=2)
                with budget.acquire(1000, lambda: None):
                    pass
        with budget.acquire(12288, lambda: None):
            pass

    def test_shared_context_fifo_does_not_starve_large_waiting_stage(self):
        budget = bridge.SharedContextBudget(12288)
        large_checked, small_checked = threading.Event(), threading.Event()
        large_entered, large_release, small_entered = threading.Event(), threading.Event(), threading.Event()

        def large():
            with budget.acquire(12000, large_checked.set):
                large_entered.set()
                self.assertTrue(large_release.wait(2))

        def small():
            with budget.acquire(1000, small_checked.set):
                small_entered.set()

        with ThreadPoolExecutor(max_workers=2) as jobs:
            try:
                with budget.acquire(1000, lambda: None):
                    first = jobs.submit(large)
                    self.assertTrue(large_checked.wait(2))
                    second = jobs.submit(small)
                    self.assertTrue(small_checked.wait(2))
                    self.assertFalse(small_entered.is_set(), 'Small stage bypassed the older reservation')
                self.assertTrue(large_entered.wait(2))
                self.assertFalse(small_entered.is_set())
            finally:
                large_release.set()
            first.result(timeout=2)
            second.result(timeout=2)
        self.assertTrue(small_entered.is_set())

    def test_completion_shares_budget_across_lanes_preserves_body_and_releases_on_failure(self):
        budget = bridge.SharedContextBudget(12288)
        base = bridge.Engine('http://127.0.0.1:1', 'key', 12288, context_budget=budget)
        first = base.for_request('CharacterSkillModuleSelection', 4, lambda: True)
        second = base.for_request('SocialRumor', 4, lambda: True)
        self.assertIs(first.context_budget, second.context_budget)
        body = dict(prompt='exact prompt', n_predict=32, id_slot=first.slot, cache_prompt=True)
        raw = b'{ "content": "exact response" }'
        calls = []

        def transport(path, request, timeout):
            calls.append((path, request, timeout))
            self.assertIs(request, body)
            self.assertEqual(budget.used, 12288)
            return json.loads(raw), raw

        first.http = transport
        self.assertEqual(first.complete(body, timeout=7, prompt_tokens=12224), (json.loads(raw), raw))
        self.assertEqual(calls, [('/completion', body, 7)])
        with patch.object(first, 'http', side_effect=bridge.InferenceTransportError('native unavailable')):
            with self.assertRaises(bridge.InferenceTransportError):
                first.complete(body, prompt_tokens=12224)
        with budget.acquire(12288, lambda: None):
            pass
        with self.assertRaises(ValueError):
            first.complete(body, prompt_tokens=12225)

    def test_finite_choice_reserves_native_tokenized_prompt_and_full_output(self):
        budget = bridge.SharedContextBudget(12288)
        engine = bridge.Engine('http://127.0.0.1:1', 'key', 12288, context_budget=budget)
        body = dict(prompt='unchanged finite choice', n_predict=32)
        paths = []

        def transport(path, request, timeout=45):
            paths.append(path)
            if path == '/tokenize':
                self.assertEqual(request, dict(content=body['prompt'], add_special=True, parse_special=True))
                return dict(tokens=[1, 2, 3]), b'unchanged token bytes'
            self.assertIs(request, body)
            self.assertEqual(budget.used, 3 + 32 + 32)
            return {'content': '2'}, b'original finite choice'

        engine.http = transport
        self.assertEqual(engine.complete(body), ({'content': '2'}, b'original finite choice'))
        self.assertEqual(paths, ['/tokenize', '/completion'])
        with patch.object(engine, 'http') as native:
            with self.assertRaises(ValueError):
                engine.complete(dict(body, n_predict=-1), prompt_tokens=3)
            native.assert_not_called()

    def test_staged_call_reuses_token_count_and_records_shared_budget(self):
        budget = bridge.SharedContextBudget(12288)
        engine = bridge.Engine('http://127.0.0.1:1', 'key', 12288,
                               profile='CharacterSkillModuleSelection', context_budget=budget)
        transport = self.fake_transport(engine, 'allowed')
        paths = []

        def http(path, body=None, timeout=45):
            paths.append(path)
            if path == '/completion':
                self.assertEqual(budget.used, 2 + 32 + 32)
            return transport(path, body, timeout)

        engine.http = http
        with TemporaryDirectory() as temporary:
            folder = Path(temporary)
            self.assertEqual(engine.call(self.messages('test'), self.schema('allowed'),
                lambda native: native, folder, 'selection', 32), {'value': 'allowed'})
            admission = json.loads((folder / 'selection-shared-kv-admission.json').read_text())
            self.assertEqual(admission['reservedTokens'], 66)
            self.assertEqual(admission['capacityTokens'], 12288)
            self.assertFalse(admission['truncatedInput'])
        self.assertEqual(paths, ['/apply-template', '/tokenize', '/completion'])

    def test_content_rejection_and_transient_transport_failures_stay_distinct(self):
        self.assertFalse(bridge.retryable_failure(ValueError('invalid selected effect evidence')))
        self.assertFalse(bridge.retryable_failure(ValidationError('schema rejected')))
        self.assertTrue(bridge.retryable_failure(TimeoutError('native response timeout')))
        self.assertTrue(bridge.retryable_failure(ConnectionError('native endpoint unavailable')))
        self.assertTrue(bridge.retryable_failure(bridge.InferenceTransportError('native HTTP 503')))

    def test_native_completion_preserves_original_response_bytes(self):
        raw = b'{ "content": "original", "stop": true, "stop_type": "eos", "truncated": false }'
        received = []

        class Native(BaseHTTPRequestHandler):
            def do_POST(self):
                received.append((self.path, self.headers['Authorization'],
                    self.rfile.read(int(self.headers['Content-Length']))))
                self.send_response(200)
                self.send_header('Content-Length', str(len(raw)))
                self.end_headers()
                self.wfile.write(raw)

            def log_message(self, *args):
                pass

        with ThreadingHTTPServer(('127.0.0.1', 0), Native) as server:
            worker = threading.Thread(target=server.serve_forever, daemon=True)
            worker.start()
            try:
                engine = bridge.Engine('http://127.0.0.1:' + str(server.server_port),
                    'unit-key', caller_connected=lambda: True)
                value, original = engine.http('/completion', {'prompt': 'exact'}, timeout=3)
                self.assertEqual(value, json.loads(raw))
                self.assertEqual(original, raw)
                self.assertEqual(received, [('/completion', 'Bearer unit-key', b'{"prompt":"exact"}')])
            finally:
                server.shutdown()
                worker.join(timeout=2)

    def test_caller_abort_closes_native_socket_before_generation_finishes(self):
        ready, native_closed, connected = threading.Event(), threading.Event(), threading.Event()
        connected.set()

        class Native(BaseHTTPRequestHandler):
            def do_POST(self):
                self.rfile.read(int(self.headers['Content-Length']))
                self.connection.settimeout(3)
                ready.set()
                if self.rfile.read(1) == b'':
                    native_closed.set()

            def log_message(self, *args):
                pass

        with ThreadingHTTPServer(('127.0.0.1', 0), Native) as server:
            worker = threading.Thread(target=server.serve_forever, daemon=True)
            worker.start()
            try:
                engine = bridge.Engine('http://127.0.0.1:' + str(server.server_port),
                    'unit-key', caller_connected=connected.is_set)
                with ThreadPoolExecutor(max_workers=1) as jobs:
                    result = jobs.submit(engine.http, '/completion', {'prompt': 'bounded'}, 3)
                    self.assertTrue(ready.wait(2), 'Native request did not arrive')
                    connected.clear()
                    with self.assertRaises(ConnectionAbortedError):
                        result.result(timeout=2)
                    self.assertTrue(native_closed.wait(2), 'Cancelled native socket remained open')
            finally:
                server.shutdown()
                worker.join(timeout=2)

    @staticmethod
    def schema(value):
        return {
            'type': 'object',
            'additionalProperties': False,
            'required': ['value'],
            'properties': {'value': {'type': 'string', 'enum': [value]}},
        }

    @staticmethod
    def messages(profile):
        return [
            {'role': 'system', 'content': 'Return the bounded test value.'},
            {'role': 'user', 'content': profile},
        ]

    @staticmethod
    def fake_transport(engine, value, completion_barrier=None, captured=None):
        def http(path, body=None, timeout=45):
            engine.require_connected()
            if path == '/apply-template':
                return {'prompt': 'prompt:' + engine.profile}, b'{"prompt":"bounded"}'
            if path == '/tokenize':
                return {'tokens': [1, 2]}, b'{"tokens":[1,2]}'
            if path != '/completion':
                raise AssertionError('Unexpected native path: ' + path)
            if captured is not None:
                captured.append(body)
            if completion_barrier is not None:
                completion_barrier.wait(timeout=5)
            response = {
                'content': json.dumps({'value': value}, separators=(',', ':')),
                'tokens': [1],
                'stop': True,
                'stop_type': 'eos',
                'truncated': False,
            }
            return response, json.dumps(response, separators=(',', ':')).encode('utf8')
        return http

    def test_shared_kv_lanes_reserve_speech_short_and_two_background_workers(self):
        base = bridge.Engine('http://127.0.0.1:1', 'unit-key', 10240)
        lanes = bridge.RequestLanes(base, 4)
        deadline = time.monotonic() + 2
        with lanes.acquire('CharacterSkillModuleSelection', lambda: True) as first:
            with lanes.acquire('AcquiredTraitModuleSelection', lambda: time.monotonic() < deadline) as second:
                with lanes.acquire('EvolutionHistoryLegacyV2', lambda: True) as ordinary:
                    with lanes.acquire('BubbleLine', lambda: True) as speech:
                        self.assertEqual([first.slot, second.slot, ordinary.slot, speech.slot], [2, 3, 1, 0])
                        self.assertEqual([e.context_size for e in (first, second, ordinary, speech)], [10240] * 4)
                        checks = iter([True, False])
                        with self.assertRaises(ConnectionAbortedError):
                            with lanes.acquire('Persona', lambda: next(checks, False)):
                                self.fail('Busy ordinary worker was bypassed')
        with self.assertRaisesRegex(RuntimeError, 'bounded failure'):
            with lanes.acquire('CharacterSkillModuleSelection', lambda: True):
                raise RuntimeError('bounded failure')
        checks = iter([True, False])
        with self.assertRaises(ConnectionAbortedError):
            with lanes.acquire('AcquiredTraitModuleSelection', lambda: next(checks, False)) as disconnected:
                disconnected.require_connected()
        with lanes.acquire('CharacterSkillModuleSelection', lambda: True) as restored_first:
            with lanes.acquire('AcquiredTraitModuleSelection', lambda: True) as restored_second:
                self.assertEqual({restored_first.slot, restored_second.slot}, {2, 3})
        with lanes.acquire('Persona', lambda: True) as restored_ordinary:
            self.assertEqual(restored_ordinary.slot, 1)
        with lanes.acquire('BubbleLine', lambda: True) as restored_speech:
            self.assertEqual(restored_speech.slot, 0)

    def test_three_lanes_keep_speech_and_context_capacity_independent(self):
        base = bridge.Engine('http://127.0.0.1:1', 'unit-key', 10240)
        speech = base.for_request('BubbleLine', 3, lambda: True)
        short = base.for_request('SocialRumor', 3, lambda: True)
        history = base.for_request('EvolutionHistoryLegacyV2', 3, lambda: True)
        background = base.for_request('CharacterSkillModuleSelection', 3, lambda: True)
        self.assertEqual([background.slot, short.slot, speech.slot], [2, 1, 0])
        self.assertEqual(history.slot, 1)
        self.assertEqual(base.for_request('EvolutionHistoryLegacyV2', 4, lambda: True).slot, 1)
        self.assertEqual([e.context_size for e in (background, short, speech)], [10240] * 3)
        self.assertEqual(base.profile, None)

    def test_three_lane_pool_waits_for_bulk_without_blocking_speech_or_short(self):
        base = bridge.Engine('http://127.0.0.1:1', 'unit-key', 12288)
        lanes = bridge.RequestLanes(base, 3)
        with lanes.acquire('CharacterSkillModuleSelection', lambda: True) as bulk:
            with lanes.acquire('CharacterRecord', lambda: True) as short:
                with lanes.acquire('BubbleLine', lambda: True) as speech:
                    self.assertEqual([bulk.slot, short.slot, speech.slot], [2, 1, 0])
                    self.assertEqual([value.context_size for value in (bulk, short, speech)], [12288] * 3)
                    attempts = iter([True, False])
                    with self.assertRaises(ConnectionAbortedError):
                        with lanes.acquire('AcquiredTraitModuleSelection', lambda: next(attempts, False)):
                            self.fail('A second bulk request entered an occupied three-lane pool')
        with lanes.acquire('AcquiredTraitModuleSelection', lambda: True) as resumed:
            self.assertEqual(resumed.slot, 2)

    def test_request_factory_keeps_profile_slot_context_and_opener_isolated(self):
        self.assertEqual(Path(bridge.__file__).resolve(), BRIDGE_PATH)
        expected_interactive = {
            'Persona', 'MacroGoal', 'MoodImpulse', 'SocialRumor',
            'CharacterRecord', 'BubbleLine', 'EvolutionHistoryLegacyV2',
        }
        self.assertEqual(set(bridge.INTERACTIVE_PROFILES), expected_interactive)

        base = bridge.Engine('http://127.0.0.1:1', 'key', 12288,
                             profile='health-base', slot=0)
        connected = lambda: True
        children = [base.for_request(profile, 2, connected)
                    for profile in sorted(expected_interactive)]
        background = base.for_request('CharacterSkillModuleSelection', 2, connected)

        self.assertEqual(base.profile, 'health-base')
        self.assertEqual(base.slot, 0)
        self.assertEqual(base.context_size, 12288)
        for child in children:
            self.assertEqual(child.slot, 0)
            self.assertEqual(child.context_size, 12288)
            self.assertIs(child.caller_connected, connected)
            self.assertIsNot(child.opener, base.opener)
        self.assertEqual(background.slot, 1)
        self.assertEqual(background.context_size, 12288)
        self.assertIsNot(background.opener, base.opener)
        self.assertEqual(len({id(child.opener) for child in children + [background]}),
                         len(children) + 1)

        for profile in expected_interactive | {'CharacterSkillModuleSelection'}:
            child = base.for_request(profile, 1, connected)
            self.assertEqual(child.slot, 0)
            self.assertEqual(child.context_size, 12288)

    def test_concurrent_request_engines_keep_profile_and_native_slot_isolated(self):
        base = bridge.Engine('http://127.0.0.1:1', 'key', 12288,
                             profile='health-base', slot=0)
        interactive = base.for_request('BubbleLine', 2, lambda: True)
        background = base.for_request('CharacterSkillModuleSelection', 2, lambda: True)
        barrier = threading.Barrier(2)
        bodies = {'BubbleLine': [], 'CharacterSkillModuleSelection': []}
        interactive.http = self.fake_transport(
            interactive, 'BubbleLine', barrier, bodies['BubbleLine'])
        background.http = self.fake_transport(
            background, 'CharacterSkillModuleSelection', barrier,
            bodies['CharacterSkillModuleSelection'])

        with TemporaryDirectory() as temporary:
            root = Path(temporary)
            folders = {profile: root / profile for profile in bodies}
            for folder in folders.values():
                folder.mkdir()
            with ThreadPoolExecutor(max_workers=2) as workers:
                interactive_result = workers.submit(
                    interactive.call, self.messages('BubbleLine'),
                    self.schema('BubbleLine'), lambda native: native,
                    folders['BubbleLine'], 'selection', 32)
                background_result = workers.submit(
                    background.call, self.messages('CharacterSkillModuleSelection'),
                    self.schema('CharacterSkillModuleSelection'), lambda native: native,
                    folders['CharacterSkillModuleSelection'], 'selection', 32)
                self.assertEqual(interactive_result.result(timeout=10),
                                 {'value': 'BubbleLine'})
                self.assertEqual(background_result.result(timeout=10),
                                 {'value': 'CharacterSkillModuleSelection'})

        self.assertEqual(base.profile, 'health-base')
        self.assertEqual(interactive.profile, 'BubbleLine')
        self.assertEqual(background.profile, 'CharacterSkillModuleSelection')
        for profile, expected_slot in [('BubbleLine', 0),
                                       ('CharacterSkillModuleSelection', 1)]:
            self.assertEqual(len(bodies[profile]), 1)
            body = bodies[profile][0]
            self.assertIs(body['cache_prompt'], True)
            self.assertEqual(body['id_slot'], expected_slot)
            self.assertEqual(body['n_predict'], 32)

    def test_call_rejects_a_native_value_outside_the_original_schema(self):
        engine = bridge.Engine('http://127.0.0.1:1', 'key', 12288).for_request(
            'BubbleLine', 2, lambda: True)
        engine.http = self.fake_transport(engine, 'not-allowed')
        with TemporaryDirectory() as temporary:
            folder = Path(temporary) / 'request'
            folder.mkdir()
            with self.assertRaises(ValidationError):
                engine.call(self.messages('BubbleLine'), self.schema('allowed'),
                            lambda native: native, folder, 'selection', 32)

    def test_disconnected_caller_stops_before_native_http(self):
        checks = []

        def disconnected():
            checks.append(True)
            return False

        engine = bridge.Engine('http://127.0.0.1:1', 'key', 12288).for_request(
            'BubbleLine', 2, disconnected)
        with TemporaryDirectory() as temporary:
            folder = Path(temporary) / 'request'
            folder.mkdir()
            with patch.object(engine.opener, 'open') as native_open:
                with self.assertRaises(ConnectionAbortedError):
                    engine.call(self.messages('BubbleLine'), self.schema('BubbleLine'),
                                lambda native: native, folder, 'selection', 32)
                native_open.assert_not_called()
        self.assertTrue(checks)


if __name__ == '__main__':
    unittest.main()
