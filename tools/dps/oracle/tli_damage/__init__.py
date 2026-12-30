"""Standalone traceable damage model. Explicit normalized inputs, not an item parser."""
from .engine import calculate, compare, ModelError
__all__ = ["calculate", "compare", "ModelError"]
