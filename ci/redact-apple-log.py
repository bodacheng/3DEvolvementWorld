#!/usr/bin/env python3
"""Redact bound Apple credential metadata before console AND artifact logging."""
import os
import sys

values = [(os.environ.get(name), label) for name, label in [('API_KEY', '[REDACTED_KEY_ID]'), ('API_ISSUER', '[REDACTED_ISSUER_ID]')]]
for line in sys.stdin:
    for value, label in values:
        if value:
            line = line.replace(value, label)
    sys.stdout.write(line)
