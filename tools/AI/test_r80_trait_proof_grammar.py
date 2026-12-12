"""CPU-only checks for the exact single-effect trait evidence grammar.

The fixture enumerates supplied IDs and never invokes a model or repairs output.
"""
from copy import deepcopy
import itertools
import json
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from jsonschema import ValidationError

import r80_game_bridge as bridge
from test_r80_name_grammar import regex_for


def make_native(values, gameplay, modules):
    values = sorted(values)
    gameplay = set(gameplay)
    others = [value for value in values if value not in gameplay]
    branches = []
    for length in range(1, len(values) + 1):
        for first in range(length):
            slots = [others] * first + [sorted(gameplay)] + [values] * (length - first - 1)
            branches.append(dict(type='array', minItems=length, maxItems=length,
                items=[dict(type='string', enum=slot) for slot in slots], additionalItems=False))
    evidence = dict(type='array', minItems=1, maxItems=len(values),
        uniqueItems=True, items=dict(type='string', enum=values), anyOf=branches)
    decision_properties = dict(
        requestRef=dict(type='string', enum=['request:exact']),
        selectionId=dict(type='string', enum=['selection:exact']),
        positiveModuleIds=dict(type='array', minItems=1, maxItems=1,
            items=dict(type='string', enum=list(modules))),
        drawbackModuleIds=dict(type='array', enum=[[]]),
        evidenceFactIds=deepcopy(evidence))
    decision = dict(type='object', additionalProperties=False,
        required=list(decision_properties), properties=decision_properties)
    proof = dict(type='array', minItems=1, maxItems=1, items=deepcopy(evidence))
    return dict(anyOf=[dict(type='object', additionalProperties=False,
        required=['decision', 'effectEvidenceFactIds'],
        properties=dict(decision=decision, effectEvidenceFactIds=proof))])


def encode(module, evidence, proof, request_ref='request:exact'):
    return json.dumps(dict(decision=dict(requestRef=request_ref,
        selectionId='selection:exact', positiveModuleIds=[module], drawbackModuleIds=[],
        evidenceFactIds=list(evidence)), effectEvidenceFactIds=[list(proof)]),
        ensure_ascii=False, separators=(',', ':'))


def compile_small(native, info):
    text = bridge.single_effect_trait_grammar(native, info)
    rules = dict(line.split(' ::= ', 1) for line in text.splitlines() if ' ::= ' in line)
    return regex_for(rules, 'root')


class TraitProofGrammarTests(unittest.TestCase):
    def test_initial_experience_domain_preserves_each_nonempty_supported_subset(self):
        values = ['E0', 'E1', 'E2']
        required = {'module:a': ['E0'], 'module:b': ['E1', 'E2']}
        native = make_native(values, values, required)
        fields = native['anyOf'][0]['properties']
        fields['decision']['properties']['evidenceFactIds'].pop('anyOf')
        fields['effectEvidenceFactIds']['items'].pop('anyOf')
        pattern = compile_small(native, dict(values=values, gameplay=values, requiredByModule=required))
        for module, allowed in required.items():
            for size in range(4):
                for selected in itertools.combinations(values, size):
                    expected = bool(set(selected).intersection(allowed))
                    self.assertEqual(bool(pattern.fullmatch(encode(module, selected, reversed(selected)))), expected)
        self.assertFalse(pattern.fullmatch(encode('module:missing', ['E0'], ['E0'])))

    def test_long_fact_references_preserve_all_input_fields_and_short_ids(self):
        first, second = 'public-fact:sha256:' + '1' * 64, 'public-fact:sha256:' + '2' * 64
        document = dict(facts={first: dict(factId=first, text='직접 작업 완료', count=17),
                               second: dict(factId=second, text='목표 변경', count=2), 'short': dict(text='다른 사실')},
                        modules={'work': dict(requiredEvidence=[first, second])},
                        currentOffer=dict(evidence=[first, second, 'short']), remainingPlainHeaders=[first + ',' + second])
        messages = [dict(role='system', content='원래 지침'),
                    dict(role='user', content=json.dumps(document, ensure_ascii=False))]
        original = deepcopy(messages)
        compact, references = bridge.selection_fact_references(messages)
        reverse = {value: key for key, value in references.items()}
        self.assertEqual(bridge.replace_fact_references(compact, reverse), original)
        self.assertEqual(messages, original)
        self.assertNotIn('short', references)
        self.assertLess(len(compact[1]['content']), len(messages[1]['content']))
        collision = deepcopy(messages)
        collision[0]['content'] += ' [[r80-fact:0000]]'
        with self.assertRaises(ValueError):
            bridge.selection_fact_references(collision)

    def test_engine_decodes_only_request_references_then_checks_original_schema(self):
        identity = 'public-fact:sha256:' + 'a' * 64
        messages = [dict(role='system', content='choose one'),
                    dict(role='user', content=json.dumps(dict(facts={identity: dict(text='작업 완료')})))]
        schema = dict(type='object', additionalProperties=False, required=['evidenceFactIds'],
                      properties=dict(evidenceFactIds=dict(type='array', minItems=1, maxItems=1,
                          items=dict(type='string', enum=[identity]))))
        engine = bridge.Engine('http://127.0.0.1:1', 'test', profile='AcquiredTraitModuleSelection')
        output_reference = '[[r80-fact:0000]]'
        def http(path, body=None, timeout=45):
            if path == '/apply-template':
                self.assertNotIn(identity, body['messages'][1]['content'])
                return {'prompt': body['messages'][1]['content']}, b'{}'
            if path == '/tokenize':
                return {'tokens': [1, 2]}, b'{"tokens":[1,2]}'
            self.assertEqual(path, '/completion')
            value = dict(content=json.dumps(dict(evidenceFactIds=[output_reference])),
                         stop=True, stop_type='eos', truncated=False, tokens=[1])
            return value, json.dumps(value).encode()
        engine.http = http
        with TemporaryDirectory() as temporary:
            first = Path(temporary) / 'valid'; first.mkdir()
            self.assertEqual(engine.call(messages, schema, lambda native: native, first, 'selection', 32),
                             dict(evidenceFactIds=[identity]))
            second = Path(temporary) / 'invalid'; second.mkdir()
            output_reference = '[[r80-fact:9999]]'
            with self.assertRaises(ValidationError):
                engine.call(messages, schema, lambda native: native, second, 'selection', 32)

    def test_all_small_subsets_module_requirements_and_mirrored_proofs(self):
        values = ['E0', 'E1', 'E2', 'E3']
        gameplay = ['E0', 'E1']
        required = {'module:a': ['E2'], 'module:b': ['E1', 'E3']}
        info = dict(values=values, gameplay=gameplay, requiredByModule=required)
        native = make_native(values, gameplay, required)
        original_native, original_info = deepcopy(native), deepcopy(info)
        pattern = compile_small(native, info)
        self.assertEqual(native, original_native)
        self.assertEqual(info, original_info)
        all_proofs = [p for length in range(len(values) + 1)
                      for p in itertools.permutations(values, length)]
        all_proofs += [('E0', 'E0'), ('E1', 'E1')]
        for module, module_required in required.items():
            for length in range(len(values) + 1):
                for subset in itertools.combinations(values, length):
                    expected_valid = bool(set(subset) & set(gameplay)) and bool(set(subset) & set(module_required))
                    reverse = tuple(reversed(subset))
                    self.assertEqual(bool(pattern.fullmatch(encode(module, subset, reverse))), expected_valid,
                                     (module, subset, reverse))
                    if expected_valid:
                        for proof in all_proofs:
                            self.assertEqual(bool(pattern.fullmatch(encode(module, subset, proof))),
                                             proof == reverse, (module, subset, proof))
                        self.assertFalse(pattern.fullmatch(encode(module, subset, reverse, 'request:wrong')))
                    if length > 1:
                        for disordered in itertools.permutations(subset):
                            if disordered != subset:
                                self.assertFalse(pattern.fullmatch(encode(module, disordered,
                                                                          tuple(reversed(disordered)))))

    def test_quote_and_backslash_ids_are_escaped_exactly(self):
        values = ['E0', 'E1', 'E"2', 'E\\3']
        gameplay = ['E0', 'E1']
        module = 'module:"a\\b'
        required = {module: ['E"2']}
        info = dict(values=values, gameplay=gameplay, requiredByModule=required)
        native = make_native(values, gameplay, required)
        original_native, original_info = deepcopy(native), deepcopy(info)
        pattern = compile_small(native, info)
        evidence = sorted(['E0', 'E"2', 'E\\3'])
        self.assertTrue(pattern.fullmatch(encode(module, evidence, reversed(evidence))))
        self.assertFalse(pattern.fullmatch(encode(module, evidence, evidence)))
        self.assertFalse(pattern.fullmatch(encode('module:ab', evidence, reversed(evidence))))
        self.assertEqual(native, original_native)
        self.assertEqual(info, original_info)

    def test_twenty_four_facts_keep_a_bounded_declared_grammar(self):
        values = ['E%02d' % index for index in range(24)]
        gameplay = ['E00', 'E01']
        required = {'module:a': ['E02'], 'module:b': ['E01', 'E03']}
        info = dict(values=values, gameplay=gameplay, requiredByModule=required)
        native = make_native(values, gameplay, required)
        original_native, original_info = deepcopy(native), deepcopy(info)
        text = bridge.single_effect_trait_grammar(native, info)
        rules = [line for line in text.splitlines() if ' ::= ' in line]
        self.assertTrue(any(line.startswith('root ::= ') for line in rules))
        self.assertLess(len(rules), 250)
        self.assertLess(len(text.encode('utf8')), 200_000)
        self.assertEqual(native, original_native)
        self.assertEqual(info, original_info)

    def test_impossible_required_evidence_is_explicitly_rejected(self):
        values = ['E0']
        gameplay = ['E0']
        required = {'module:a': ['E1']}
        native = make_native(values, gameplay, required)
        info = dict(values=values, gameplay=gameplay, requiredByModule=required)
        original_native, original_info = deepcopy(native), deepcopy(info)
        with self.assertRaises(ValueError):
            bridge.single_effect_trait_grammar(native, info)
        self.assertEqual(native, original_native)
        self.assertEqual(info, original_info)


if __name__ == '__main__':
    unittest.main()
