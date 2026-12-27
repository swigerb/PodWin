"""Convert docs/user-guide.rst with docutils and fail on any message, including INFO.

PodWin ships the guide as reStructuredText and reads it with its own parser. Other readers, such as GitHub,
convert it, and a message such as a duplicate link target can end up in the text that they show.
"""

import argparse
import io
from pathlib import Path
import sys

from docutils.core import publish_doctree
from docutils.utils import Reporter

GUIDE = Path(__file__).resolve().parent.parent / "docs" / "user-guide.rst"

# Each sample must be reported, so that a docutils change can't turn the check into one that always passes.
REJECTED_SAMPLES = {
    "a repeated external link name": "`help <https://a.example>`_ and `help <https://b.example>`_\n",
    "a link name that repeats a heading": "Help\n====\n\nText\n\nMore\n====\n\n`Help <help.rst>`_\n",
    "a title underline that is too short": "Guide\n====\n\nText\n",
    "a link to a missing heading": "See `Missing`_.\n",
}


def messages(source, name):
    """Return what docutils reports while it parses the source and resolves its links."""
    report = io.StringIO()
    publish_doctree(
        source,
        source_path=name,
        settings_overrides={
            "_disable_config": True,
            "file_insertion_enabled": False,
            "halt_level": Reporter.SEVERE_LEVEL + 1,
            "input_encoding": "unicode",
            "report_level": Reporter.INFO_LEVEL,
            "warning_stream": report,
        },
    )
    return report.getvalue().strip()


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("guide", nargs="?", type=Path, default=GUIDE)
    guide = parser.parse_args().guide

    for description, sample in REJECTED_SAMPLES.items():
        if not messages(sample, "sample"):
            sys.exit(f"The check accepts {description}, so it proves nothing.")

    # The guide keeps its byte order mark, which converters count as part of the title, so the check keeps it too.
    found = messages(guide.read_bytes().decode("utf-8"), guide.name)
    if found:
        sys.exit(f"docutils reports problems in the user guide:\n{found}")
    print(f"docutils reports nothing in {guide.name}.")


if __name__ == "__main__":
    main()
