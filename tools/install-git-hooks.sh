#!/usr/bin/env bash
# One-time setup for everyone: use the repository's git hooks (blocks commits with missing .meta files).
set -e
cd "$(git rev-parse --show-toplevel)"
git config core.hooksPath tools/git-hooks
chmod +x tools/git-hooks/pre-commit tools/check-asset-metas.sh 2>/dev/null || true
echo "Git hooks installed (core.hooksPath = tools/git-hooks)."
