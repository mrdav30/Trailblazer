"""Check rendered guides, local links, and anchors in the assembled Pages site.

Run from the repository root after copying the DocFX and coverage outputs:

    python .assets/scripts/check-pages.py artifacts/pages docs/site/guides

The first argument is the assembled site root. The second is the guide source
directory. The check is offline and exits nonzero on missing files or anchors.
"""

import argparse
import json
from html.parser import HTMLParser
from pathlib import Path
from urllib.parse import unquote, urljoin, urlsplit


PUBLIC_ROOT = "https://mrdav30.github.io/Trailblazer/"
PUBLIC_SITE = urlsplit(PUBLIC_ROOT)


class Page(HTMLParser):
    def __init__(self, path):
        super().__init__()
        self.anchors = set()
        self.links = set()
        self.feed(path.read_text(encoding="utf-8"))
        self.close()

    def handle_starttag(self, tag, attributes):
        attributes = dict(attributes)
        if attributes.get("id"):
            self.anchors.add(attributes["id"])
        # ReportGenerator and older HTML can use named anchors.
        if tag == "a" and attributes.get("name"):
            self.anchors.add(attributes["name"])
        link = attributes.get("href") if tag in {"a", "link"} else attributes.get("src")
        if link:
            self.links.add(link)


def check_site(site, guides):
    guide_sources = list(guides.rglob("*.md"))
    if not guide_sources:
        raise SystemExit(f"No guide sources found in {guides}")

    required = {
        "index.html",
        "toc.json",
        "api/toc.json",
        "api/Trailblazer.html",
        "api/Trailblazer.Heightmaps.html",
        "api/Trailblazer.Navigation.html",
        "api/Trailblazer.Pathing.html",
        "api/Trailblazer.Navigation.GravitasNavigator2D.html",
        "api/Trailblazer.Navigation.GravitasNavigator3D.html",
        "assets/icon_128x128.png",
        "public/main.css",
        "public/main.js",
        # DocFX loads the search worker and index dynamically.
        "public/search-worker.min.js",
        "index.json",
        "coverage/index.html",
        "coverage/Summary.json",
        "coverage/badge_branchcoverage.svg",
    }
    required.update(
        (Path("guides") / source.relative_to(guides).with_suffix(".html")).as_posix()
        for source in guide_sources
    )
    problems = [
        f"Missing Pages file: {route}" for route in sorted(required)
        if not (site / route).is_file()
    ]

    pages = {path: Page(path) for path in site.rglob("*.html")}
    links_by_path = {path: page.links for path, page in pages.items()}
    for toc in site.rglob("toc.json"):
        # Modern DocFX builds navigation from JSON after loading the page.
        links = set()
        items = list(json.loads(toc.read_text(encoding="utf-8"))["items"])
        while items:
            item = items.pop()
            if item.get("href"):
                links.add(item["href"])
            items.extend(item.get("items", []))
        links_by_path[toc] = links

    for path, links in links_by_path.items():
        route = path.relative_to(site).as_posix()
        for link in sorted(links):
            authored = urlsplit(link)
            url = urlsplit(urljoin(PUBLIC_ROOT + route, link))
            if url.netloc != PUBLIC_SITE.netloc or url.scheme not in {"http", "https"}:
                continue
            if not url.path.startswith(PUBLIC_SITE.path):
                # Explicit URLs may point to other projects on the same host.
                if not (authored.scheme or authored.netloc):
                    problems.append(f"{route} -> {link} (outside the Pages site)")
                continue

            target = (site / unquote(url.path[len(PUBLIC_SITE.path):])).resolve()
            if target.is_dir():
                target /= "index.html"
            if not target.is_relative_to(site) or not target.is_file():
                problems.append(f"{route} -> {link} (missing file)")
            elif target in pages and url.fragment:
                anchor = unquote(url.fragment)
                # HTML defines #top even when the page has no matching element.
                if anchor.lower() != "top" and anchor not in pages[target].anchors:
                    problems.append(f"{route} -> {link} (missing anchor)")

    if problems:
        raise SystemExit("\n".join(sorted(problems)))
    print(f"Checked {len(pages)} rendered pages and {len(required)} required files.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("site", type=Path)
    parser.add_argument("guides", type=Path)
    args = parser.parse_args()
    check_site(args.site.resolve(), args.guides)
