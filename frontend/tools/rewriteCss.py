import os
import re
import ssl
import sys
from pathlib import Path
from urllib.parse import urlsplit
from urllib.request import Request, urlopen
from urllib.error import URLError, HTTPError


WAYBACK_URL = re.compile(
    r"""
    (
        (?:
            https?://web\.archive\.org
        )?
        /web/
        ([^/]+)
        /
        (https?://[^)'"\s]+)
    )
    """,
    re.IGNORECASE | re.VERBOSE
)

SSL_CONTEXT = ssl._create_unverified_context()


def get_asset_path(url):
    parsed = urlsplit(url)

    path = parsed.path.lstrip("/")

    # static.rbxcdn.com/images/GamesPage/arrow_right.png
    # -> GamesPage/arrow_right.png
    if path.lower().startswith("images/"):
        path = path[7:]

    path = Path(path)

    parts = []

    for part in path.parts:
        if not part or part in (".", ".."):
            continue

        # make token
        part = re.sub(r'[<>:"/\\|?*]', "_", part)

        if part:
            parts.append(part)

    if not parts:
        return Path("unknown")

    return Path(*parts)


def make_wayback_url(match):
    full = match.group(1)

    if full.startswith("http://") or full.startswith("https://"):
        return full

    return f"https://web.archive.org{full}"


def find_styles_dir(css_file):
    current = css_file.parent

    while True:
        if current.name.lower() == "styles":
            return current

        if current.parent == current:
            raise RuntimeError(
                f'Could not find a parent directory named "styles" for {css_file}'
            )

        current = current.parent


def find_images_dir(css_file):
    styles_dir = find_styles_dir(css_file)

    # styles/ and assets/ must be siblings
    assets_dir = styles_dir.parent / "assets"
    images_dir = assets_dir / "images"

    if not assets_dir.exists():
        raise RuntimeError(
            f'Could not find "assets" beside styles directory: {assets_dir}'
        )

    if not assets_dir.is_dir():
        raise RuntimeError(
            f'"assets" is not a directory: {assets_dir}'
        )

    if not images_dir.exists():
        images_dir.mkdir(parents=True, exist_ok=True)

    return images_dir


def download_file(wayback_url, output):
    if output.exists():
        print(f"[exists]  {output}")
        return True

    output.parent.mkdir(parents=True, exist_ok=True)

    try:
        request = Request(
            wayback_url,
            headers={
                "User-Agent": (
                    "Mozilla/5.0 "
                    "(Windows NT 10.0; Win64; x64) "
                    "AppleWebKit/537.36 "
                    "(KHTML, like Gecko) "
                    "Chrome/131.0 Safari/537.36"
                ),
                "Accept": "*/*",
                "Accept-Language": "en-US,en;q=0.9",
                "Referer": "https://web.archive.org/"
            }
        )

        with urlopen(
            request,
            timeout=30,
            context=SSL_CONTEXT
        ) as response:
            data = response.read()

        output.write_bytes(data)

        print(f"[download] {wayback_url}")
        print(f"           -> {output}")

        return True

    except HTTPError as e:
        print(f"[failed]  {wayback_url}")
        print(f"          HTTP {e.code}: {e.reason}")
        return False

    except URLError as e:
        print(f"[failed]  {wayback_url}")
        print(f"          {e}")
        return False

    except TimeoutError as e:
        print(f"[failed]  {wayback_url}")
        print(f"          timeout: {e}")
        return False

    except OSError as e:
        print(f"[failed]  {wayback_url}")
        print(f"          {e}")
        return False


def rewrite_css(css, css_file):
    images_dir = find_images_dir(css_file)

    urls = {}

    def collect(match):
        original_url = match.group(3)
        wayback_url = make_wayback_url(match)
        asset_path = get_asset_path(original_url)

        # group(1) is the complete matched Wayback URL
        urls[match.group(1)] = {
            "original": original_url,
            "wayback": wayback_url,
            "asset_path": asset_path
        }

        return match.group(0)

    WAYBACK_URL.sub(collect, css)

    for data in urls.values():
        output = images_dir / data["asset_path"]

        download_file(
            data["wayback"],
            output
        )

    # Find path from this CSS file to assets/images
    relative_images = Path(
        os.path.relpath(
            images_dir,
            css_file.parent
        )
    )

    def replace(match):
        data = urls[match.group(1)]

        return (
            f"{relative_images.as_posix()}/"
            f"{data['asset_path'].as_posix()}"
        )

    return WAYBACK_URL.sub(replace, css)


def main():
    if len(sys.argv) < 2:
        print("usage: python pythagora.py input.css")
        sys.exit(1)

    input_file = Path(sys.argv[1]).resolve()

    if not input_file.exists():
        print(f"file not found: {input_file}")
        sys.exit(1)

    if input_file.suffix.lower() != ".css":
        print(f"not a CSS file: {input_file}")
        sys.exit(1)

    try:
        css = input_file.read_text(
            encoding="utf-8",
            errors="replace"
        )

        css = rewrite_css(css, input_file)

        # overwrite original CSS
        input_file.write_text(
            css,
            encoding="utf-8"
        )

        styles_dir = find_styles_dir(input_file)
        assets_dir = styles_dir.parent / "assets"
        images_dir = assets_dir / "images"

        print()
        print(f"CSS:    {input_file}")
        print(f"Styles: {styles_dir}")
        print(f"Assets: {assets_dir}")
        print(f"Images: {images_dir}")

    except RuntimeError as e:
        print(f"[error]   {e}")
        sys.exit(1)


if __name__ == "__main__":
    main()