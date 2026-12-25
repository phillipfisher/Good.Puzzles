"""Structural checks for pre-implementation artifacts; not gameplay tests."""
import json
from pathlib import Path
from jsonschema import Draft202012Validator, FormatChecker
ROOT=Path(__file__).resolve().parents[1]
for schema,name in [('attempt','sliding-attempt'),('attempt','jigsaw-attempt'),('profile','profile')]:
    s=json.loads((ROOT/'schemas'/f'{schema}.schema.json').read_text())
    Draft202012Validator.check_schema(s)
    v=Draft202012Validator(s,format_checker=FormatChecker())
    v.validate(json.loads((ROOT/'fixtures'/f'{name}.json').read_text()))
    print(f'OK {name}')
