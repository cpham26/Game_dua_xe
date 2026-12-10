"""Download a small, recorded CC0 material library for the separate art review.

Run with Blender's bundled Python. Never writes into Unity Assets.
"""
import concurrent.futures
import hashlib
import json
from pathlib import Path
import re
import sys

import requests

sys.stdout.reconfigure(encoding='utf-8', errors='replace')
ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'Art' / 'AuroraIsland' / 'Realism-Review'
TEX = OUT / 'Textures'
UA = {'User-Agent': 'AuroraIsland-LocalArtReview/1.0 (personal Blender asset study)'}
MATERIALS = {
    'plaster': ('plastered_wall_04', 2.0),
    'concrete': ('concrete_wall_006', 2.0),
    'stone': ('castle_brick_02_red', 3.0),
    'wood': ('wood_planks_grey', 2.0),
    'ground': ('aerial_grass_rock', 4.0),
    'asphalt': ('asphalt_02', 3.0),
    'rock': ('rock_boulder_dry', 3.0),
    'bark': ('bark_brown_01', 2.0),
    'wood_grain': ('wood_table_001', 2.0),
    'pine_bark': ('pine_bark', 1.2),
    'palm_bark': ('palm_tree_bark', 1.8),
}
REFERENCES = [
    {'title': 'Nhà phố Hội An', 'url': 'https://en.wikipedia.org/wiki/H%E1%BB%99i_An',
     'use': 'Tỷ lệ nhà phố hẹp, hiên che nắng, cửa chớp gỗ, mái ngói đất nung; đổi màu và chi tiết theo Aurora.'},
    {'title': 'Shophouse / nhà phố thương mại', 'url': 'https://en.wikipedia.org/wiki/Shophouse',
     'use': 'Nhịp gian, cửa hàng tầng trệt, loggia và lối đi có mái.'},
    {'title': 'Thông ba lá — Pinus kesiya', 'url': 'https://en.wikipedia.org/wiki/Pinus_kesiya',
     'use': 'Thân có vỏ nứt dọc, phân cành không đều, cụm kim dài; tránh tán dạng nón đặc.'},
    {'title': 'Dừa ven biển — Cocos nucifera', 'url': 'https://en.wikipedia.org/wiki/Coconut',
     'use': 'Thân cong có sẹo vòng, cuống lá uốn, nhiều lá chét rủ hai bên.'},
    {'title': 'Cây me tây — Samanea saman', 'url': 'https://en.wikipedia.org/wiki/Samanea_saman',
     'use': 'Cành vươn ngang và tán ô rộng có khe sáng, nhiều lá kép nhỏ.'},
    {'title': 'Lam che nắng trong kiến trúc nhiệt đới', 'url': 'https://en.wikipedia.org/wiki/Brise_soleil',
     'use': 'Lam che nắng, mái đua, hành lang thoáng, vật liệu bê tông và gỗ ngoài trời.'},
    {'title': 'Mặt dựng kính', 'url': 'https://en.wikipedia.org/wiki/Curtain_wall_(architecture)',
     'use': 'Thanh đố, gioăng, độ phản xạ và đường nối tấm mặt dựng.'},
]


def get(url):
    response = requests.get(url, headers=UA, timeout=45)
    response.raise_for_status()
    return response


def material(item):
    key, (asset, size) = item
    directory = TEX / key
    directory.mkdir(parents=True, exist_ok=True)
    metadata_path = directory / 'source-files.json'
    if metadata_path.exists():
        data = json.loads(metadata_path.read_text('utf-8'))
    else:
        data = get('https://api.polyhaven.com/files/' + asset).json()
        metadata_path.write_text(json.dumps(data, indent=2), 'utf-8')
    maps = {}
    for channel, map_key in [('Diffuse', 'color'), ('nor_gl', 'normal'), ('Rough', 'roughness')]:
        source = data.get(channel, {}).get('2k', {}).get('jpg')
        if source is None:
            source = data[channel]['1k']['jpg']
        path = directory / (map_key + '.jpg')
        if not path.exists():
            path.write_bytes(get(source['url']).content)
        digest = hashlib.md5(path.read_bytes()).hexdigest()
        if digest != source['md5']:
            raise ValueError('Downloaded texture checksum mismatch: ' + str(path))
        maps[map_key] = {'file': str(path.relative_to(OUT)).replace('\\', '/'),
                         'url': source['url'], 'md5': digest}
    print('MATERIAL_READY', key, asset, flush=True)
    return key, {'asset': asset, 'source': 'https://polyhaven.com/a/' + asset,
                 'license': 'CC0-1.0', 'tile_metres': size, 'maps': maps}


def reference(row):
    try:
        html = get(row['url']).text
        title = re.search(r'<title>(.*?)</title>', html, re.S)
        row['retrieved'] = True
        row['page_title'] = title.group(1) if title else row['title']
        # Source links only: outside photographs are not shipped as our own art.
        images = re.findall(r'<img[^>]+src="([^"]+)"', html)
        row['photo_links'] = [('https:' + p if p.startswith('//') else p)
                              for p in images if '/commons/' in p and not '.svg' in p][:4]
    except Exception as exc:
        row['retrieved'] = False
        row['error'] = str(exc)
    print('REFERENCE', row['title'], row['retrieved'], flush=True)
    return row


def main():
    TEX.mkdir(parents=True, exist_ok=True)
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        rows = list(pool.map(material, MATERIALS.items()))
    (OUT / 'Material-Sources.json').write_text(json.dumps(dict(rows), ensure_ascii=False, indent=2), 'utf-8')
    with concurrent.futures.ThreadPoolExecutor(max_workers=3) as pool:
        refs = list(pool.map(reference, REFERENCES))
    (OUT / 'References.json').write_text(json.dumps(refs, ensure_ascii=False, indent=2), 'utf-8')
    lighting = TEX / 'lighting'
    lighting.mkdir(exist_ok=True)
    data = get('https://api.polyhaven.com/files/kloppenheim_06_puresky').json()
    source = data['hdri']['2k']['hdr']
    path = lighting / 'coastal-sky.hdr'
    if not path.exists():
        path.write_bytes(get(source['url']).content)
    if hashlib.md5(path.read_bytes()).hexdigest() != source['md5']:
        raise ValueError('Environment HDRI checksum mismatch')
    (OUT / 'Lighting-Source.json').write_text(json.dumps({
        'source': 'https://polyhaven.com/a/kloppenheim_06_puresky', 'license': 'CC0-1.0',
        'file': str(path.relative_to(OUT)).replace('\\', '/'), **source,
    }, indent=2), 'utf-8')
    print('PREPARATION_COMPLETE', flush=True)


if __name__ == '__main__':
    main()
