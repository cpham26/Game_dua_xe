"""Create a local art-review gallery, contact sheets and image-integrity report."""
import hashlib
import html
import json
from pathlib import Path
import sys

sys.stdout.reconfigure(encoding='utf-8', errors='replace')
sys.path.insert(0, str(Path.home() / 'AppData/Local/Temp/opencode/aurora-art-deps'))
from PIL import Image, ImageDraw, ImageFont, ImageStat

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'Art/AuroraIsland/Realism-Review'
FONT = 'C:/Windows/Fonts/arial.ttf'


def contacts(catalog):
    folder = OUT / 'Contact-Sheets'
    folder.mkdir(exist_ok=True)
    groups = list(dict.fromkeys(r['group'] for r in catalog))
    outputs = []
    font = ImageFont.truetype(FONT, 23)
    small = ImageFont.truetype(FONT, 17)
    for index, group in enumerate(groups):
        rows = [r for r in catalog if r['group'] == group]
        columns = min(4, len(rows))
        w, h = 480, 420
        sheet = Image.new('RGB', (w * columns, 84 + h * ((len(rows) + columns - 1) // columns)), '#eeeae1')
        draw = ImageDraw.Draw(sheet)
        draw.text((24, 22), f'AURORA / {group.upper()}', fill='#233f3d', font=font)
        for n, row in enumerate(rows):
            x, y = (n % columns) * w, 84 + (n // columns) * h
            for view, dx in [('front', 0), ('rear', 240)]:
                file = OUT / 'Images' / f'{row["id"]}-{view}.png'
                if file.exists():
                    im = Image.open(file).convert('RGB')
                    im.thumbnail((238, 320))
                    sheet.paste(im, (x + dx + (238 - im.width) // 2, y + (320 - im.height) // 2))
            draw.text((x + 12, y + 328), row['name'], font=small, fill='#233f3d')
            draw.text((x + 12, y + 357), row['id'], font=small, fill='#64736d')
        filename = f'{index + 1:02d}-Toan-bo-mau.png'
        sheet.save(folder / filename)
        outputs.append({'group': group, 'file': 'Contact-Sheets/' + filename})
    return outputs


def validate(catalog):
    results = []
    for row in catalog:
        for view in ('front', 'rear'):
            path = OUT / 'Images' / f'{row["id"]}-{view}.png'
            if not path.exists():
                results.append({'id': row['id'], 'view': view, 'missing': True})
                continue
            with Image.open(path) as im:
                im.load()
                values = ImageStat.Stat(im.convert('RGB'))
                results.append({'id': row['id'], 'view': view, 'width': im.width, 'height': im.height,
                                'stddev': values.stddev, 'valid': min(values.stddev) > 3,
                                'sha256': hashlib.sha256(path.read_bytes()).hexdigest()})
    report = {'expected_images': len(catalog) * 2, 'found_images': sum(not r.get('missing', False) for r in results),
              'missing': [r for r in results if r.get('missing')],
              'blank_or_flat': [r for r in results if r.get('valid') is False], 'images': results}
    (OUT / 'Image-Validation.json').write_text(json.dumps(report, ensure_ascii=False, indent=2), 'utf-8')
    return report


def thumbnails():
    directory = OUT / 'Thumbnails'
    directory.mkdir(exist_ok=True)
    for path in (OUT / 'Images').glob('*.png'):
        with Image.open(path) as im:
            im = im.convert('RGB')
            im.thumbnail((720, 540))
            im.save(directory / (path.stem + '.webp'), 'WEBP', quality=86, method=5)


def gallery(catalog, contact_sheets):
    groups = list(dict.fromkeys(r['group'] for r in catalog))
    heroes = json.loads((OUT / 'Hero-Images.json').read_text('utf-8')) if (OUT / 'Hero-Images.json').exists() else []
    hero_names = ['Phố ven vịnh', 'Công viên & cây xanh', 'Nhà ở ven biển', 'Đèo Rừng Thông',
                  'Ngói, cửa & mặt tường', 'Gỗ & kim loại', 'Lá dừa', 'Cành và kim thông', 'Bệnh viện', 'Trung tâm bơi']
    refs = [r for r in json.loads((OUT / 'References.json').read_text('utf-8')) if r['retrieved']]
    source_links = ''.join(f'<a href="{html.escape(r["url"])}" target="_blank" rel="noreferrer">{html.escape(r["title"])}</a>' for r in refs)
    cards = []
    for n, row in enumerate(catalog):
        key, name = row['id'], html.escape(row['name'])
        group = html.escape(row['group'])
        cards.append(f'''<article class="card" data-group="{group}" data-search="{name} {key}">
<button class="picture" data-open="{n}" aria-label="Xem {name}"><img loading="lazy" src="Thumbnails/{key}-front.webp" alt="Mô hình 3D {name}"><span class="inspect">Xem hai góc ↗</span></button>
<div class="caption"><div><span class="category">{group}</span><h3>{name}</h3></div><span class="number">{n + 1:02d}</span></div></article>''')
    hero_cards = ''.join(f'<button class="scene-card" data-scene="{i}"><img loading="lazy" src="Thumbnails/{Path(f).stem}.webp" alt="{hero_names[i]}"><span>{hero_names[i]} ↗</span></button>' for i, f in enumerate(heroes))
    filters = ''.join(f'<button class="filter" data-filter="{html.escape(g)}">{html.escape(g)}</button>' for g in groups)
    sheets = ''.join(f'<a href="{r["file"]}" target="_blank">{html.escape(r["group"])} ↗</a>' for r in contact_sheets)
    document = '''<!doctype html><html lang="vi"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Aurora — Bộ mẫu môi trường 3D chờ duyệt</title>
<style>
:root{--ink:#203b35;--muted:#68756b;--paper:#f2f0e9;--line:#d8ddd2;--accent:#a85137}*{box-sizing:border-box}html{scroll-behavior:smooth}body{margin:0;background:var(--paper);color:var(--ink);font-family:Arial,sans-serif}button,input{font:inherit}button,a,input{outline-offset:5px}button{cursor:pointer}a{color:inherit}header{padding:25px 4vw;display:flex;align-items:center;justify-content:space-between;border-bottom:1px solid var(--line)}.brand{font-size:20px;font-weight:700;letter-spacing:.2em}.brand small{display:block;font-size:9px;font-weight:400;letter-spacing:.24em;margin-top:7px}.status{font-size:12px;display:flex;align-items:center;gap:9px}.status:before{content:"";height:7px;width:7px;background:#b05c3e;border-radius:50%}.intro{padding:64px 4vw 35px;display:grid;grid-template-columns:1.6fr 1fr;gap:7vw;align-items:end}.eyebrow{letter-spacing:.16em;font-size:11px;color:var(--muted);text-transform:uppercase}h1{font-family:Georgia,serif;font-size:clamp(38px,4.7vw,76px);line-height:1.08;letter-spacing:-.04em;font-weight:400;margin:15px 0 0}p{font-size:15px;line-height:1.7;color:var(--muted);max-width:680px}.intro p{margin:0}.stats{display:flex;gap:36px;padding:8px 4vw 34px;font-size:12px;color:var(--muted)}.stats strong{color:var(--ink);font-size:22px;font-weight:400;margin-right:5px}.hero{margin:0 4vw;position:relative;overflow:hidden;border-radius:4px;background:#bbc1ae}.hero img{display:block;width:100%;aspect-ratio:1.8;object-fit:cover}.hero-label{position:absolute;bottom:20px;left:24px;padding:10px 14px;background:#f2f0e9ed;font-size:12px}.hero-label span{color:var(--muted);padding-left:12px}.jump{display:flex;gap:27px;padding:25px 4vw;border-bottom:1px solid var(--line);font-size:13px}.jump a{text-decoration:none}.section{padding:60px 4vw 0}.heading{display:flex;align-items:end;justify-content:space-between;gap:25px;margin-bottom:25px}h2{font:400 35px Georgia,serif;letter-spacing:-.03em;margin:10px 0 0}.heading p{font-size:13px;margin:0}.scenes{display:grid;grid-template-columns:repeat(3,1fr);gap:17px}.scene-card{border:0;background:transparent;padding:0;text-align:left;color:var(--ink)}.scene-card img{width:100%;aspect-ratio:1.6;object-fit:cover;border-radius:3px}.scene-card span{display:block;padding:12px 0;font-size:13px}.toolbar{position:sticky;top:0;z-index:2;background:#f2f0e9f5;padding:18px 0;backdrop-filter:blur(16px);border-top:1px solid var(--line);border-bottom:1px solid var(--line);margin-bottom:24px}.searchline{display:flex;gap:20px;align-items:center;justify-content:space-between;margin-bottom:15px}input{border:1px solid var(--line);background:#fff9;padding:11px 14px;border-radius:3px;color:var(--ink);min-width:280px}.count{font-size:12px;color:var(--muted)}.filters{display:flex;gap:7px;flex-wrap:wrap}.filter{border:1px solid var(--line);background:transparent;color:var(--muted);border-radius:30px;padding:8px 12px;font-size:11px}.filter.active{background:var(--ink);color:white;border-color:var(--ink)}.grid{display:grid;grid-template-columns:repeat(3,1fr);gap:28px 20px}.card[hidden]{display:none}.picture{border:0;background:#dedfd5;padding:0;position:relative;display:block;width:100%;overflow:hidden;border-radius:3px}.picture img{width:100%;display:block;aspect-ratio:1.333;object-fit:cover;transition:transform .4s}.picture:hover img{transform:scale(1.035)}.inspect{position:absolute;right:12px;bottom:12px;background:#f2f0e9eb;padding:8px 10px;border-radius:2px;font-size:10px}.caption{display:flex;align-items:center;justify-content:space-between;gap:10px;padding:16px 2px}.category{font-size:10px;text-transform:uppercase;letter-spacing:.08em;color:var(--muted)}h3{font-size:15px;font-weight:400;margin:7px 0 0}.number{font-size:11px;color:#8b9488}.reference{margin-top:65px;padding:35px 4vw 45px;border-top:1px solid var(--line)}.links{display:flex;gap:10px 24px;flex-wrap:wrap;font-size:12px;line-height:2.1}.reference h3{margin-bottom:12px}footer{border-top:1px solid var(--line);padding:25px 4vw 36px;font-size:11px;display:flex;justify-content:space-between;color:var(--muted)}dialog{padding:0;border:0;background:#f2f0e9;color:var(--ink);width:min(1280px,96vw);max-width:96vw;max-height:95vh;border-radius:5px;box-shadow:0 20px 100px #0008}dialog::backdrop{background:#0d191ce6;backdrop-filter:blur(8px)}.modal-top{padding:18px 22px;display:flex;justify-content:space-between;gap:18px;align-items:center}.modal-title{font:400 24px Georgia,serif}.close{background:transparent;border:1px solid var(--line);border-radius:50%;width:34px;height:34px;font-size:22px;color:var(--ink)}.modal-image{display:block;max-height:73vh;width:100%;object-fit:contain;background:#d6d9cf}.modal-bottom{display:flex;align-items:center;justify-content:space-between;gap:15px;padding:15px 22px}.angles{display:flex;gap:8px}.angle{padding:8px 13px;border:1px solid var(--line);background:none;color:var(--ink);border-radius:20px;font-size:12px}.angle.active{background:var(--ink);color:white}.modal-bottom a{font-size:12px}.hint{color:var(--muted);font-size:11px}.empty{display:none;color:var(--muted);padding:30px 0}
@media(max-width:900px){.intro{grid-template-columns:1fr;padding-top:40px;gap:22px}.grid{grid-template-columns:repeat(2,1fr)}.scenes{grid-template-columns:repeat(2,1fr)}.heading{display:block}.heading p{margin-top:15px}.hero img{aspect-ratio:1.55}.stats{gap:20px}.status{font-size:10px}}@media(max-width:500px){header{padding:20px 5vw}.brand{font-size:15px}.intro,.section{padding-left:5vw;padding-right:5vw}.grid{grid-template-columns:1fr}.scenes{grid-template-columns:1fr 1fr;gap:12px}.stats{gap:15px;flex-wrap:wrap}.searchline{display:block}input{width:100%;min-width:0}.count{display:block;margin-top:10px}.hero-label span,.hint{display:none}.modal-title{font-size:19px}.modal-bottom{padding:12px}.angles{gap:4px}.angle{font-size:10px;padding:7px 9px}}
</style></head><body>
<header><div class="brand">AURORA<small>ENVIRONMENT STUDY / 2026</small></div><div class="status">Bản mẫu chờ bạn duyệt</div></header>
<div class="intro"><div><span class="eyebrow">Đảo ven biển · Thư viện 3D</span><h1>Một Aurora gần với<br>đời thực hơn.</h1></div><p>Nhà phố có mái ngói rời, cửa kính có chiều sâu, bề mặt gỗ và đá có vân. Cây xanh được dựng lại với cành, cuống và từng lá. Giữ sắc xanh vịnh, đất nung và trắng ngà của đảo.</p></div>
<div class="stats"><span><strong>__COUNT__</strong> mẫu 3D</span><span><strong>2</strong> góc mỗi mẫu</span><span><strong>__HEROCOUNT__</strong> ảnh bối cảnh & chi tiết</span></div>
<div class="hero"><img src="Images/00-Pho-ven-vinh.png" alt="Phố ven vịnh Aurora dựng bằng Blender"><div class="hero-label">PHỐ VEN VỊNH<span>Ảnh kết xuất từ mô hình Blender</span></div></div>
<nav class="jump"><a href="#boi-canh">Bối cảnh & cận cảnh ↓</a><a href="#thu-vien">Toàn bộ mẫu ↓</a><a href="#nguon">Nguồn tham khảo ↓</a></nav>
<section class="section" id="boi-canh"><div class="heading"><div><span class="eyebrow">01 / Trong cùng một thế giới</span><h2>Bối cảnh & cận cảnh</h2></div><p>Bấm ảnh để xem lớn và kiểm tra vật liệu.</p></div><div class="scenes">__HEROES__</div></section>
<section class="section" id="thu-vien"><div class="heading"><div><span class="eyebrow">02 / Từng vật thể</span><h2>Toàn bộ bộ mẫu</h2></div><p>Mỗi mẫu có góc trước và góc sau.<br>Bạn có thể gửi tên mẫu cần sửa trong cuộc trò chuyện.</p></div>
<div class="toolbar"><div class="searchline"><input id="search" aria-label="Tìm mẫu 3D" placeholder="Tìm nhà, cây, công trình…" type="search"><span class="count" id="count"></span></div><div class="filters"><button class="filter active" data-filter="all">Tất cả</button>__FILTERS__</div></div><div class="grid" id="grid">__CARDS__</div><div class="empty" id="empty">Không tìm thấy mẫu phù hợp.</div></section>
<section class="reference" id="nguon"><h3>Ảnh tổng hợp để xem hoặc gửi nhanh</h3><div class="links">__SHEETS__</div><h3 style="margin-top:30px">Tham khảo từ ngoài đời</h3><div class="links">__SOURCES__<a href="https://polyhaven.com/license" target="_blank">Vật liệu Poly Haven · CC0</a></div><p>Toàn bộ ảnh mẫu ở trên được render từ Blender. Ánh sáng và phản xạ là bản trình bày để duyệt hình dáng, vật liệu; chất lượng khi chạy trong game sẽ được kiểm tra ở bước tích hợp sau khi bạn duyệt.</p></section>
<footer><span>AURORA / Bộ mẫu môi trường 3D</span><span>Chưa đưa bộ mẫu mới vào game.</span></footer>
<dialog id="viewer"><div class="modal-top"><span class="modal-title" id="title"></span><button class="close" aria-label="Đóng ảnh">×</button></div><img class="modal-image" id="large" alt=""><div class="modal-bottom"><div class="angles"><button class="angle active" data-view="front">Góc trước</button><button class="angle" data-view="rear">Góc sau</button></div><span class="hint">← → đổi góc · Esc đóng</span><a id="original" href="#" target="_blank">Ảnh gốc ↗</a></div></dialog>
<script>
const catalog=__JSON__,heroes=__HEROJSON__,heroNames=__HERONAMES__;
const normalize=s=>s.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g,'').replace(/đ/g,'d');
let group='all',active=0,view='front',scene=false;const viewer=document.querySelector('#viewer'),large=document.querySelector('#large');
function filter(){let count=0;const query=normalize(document.querySelector('#search').value);document.querySelectorAll('.card').forEach(c=>{c.hidden=!(group==='all'||c.dataset.group===group)||!normalize(c.dataset.search).includes(query);if(!c.hidden)count++});document.querySelector('#count').textContent=`${count} / ${catalog.length} mẫu`;document.querySelector('#empty').style.display=count?'none':'block'}
document.querySelector('#search').addEventListener('input',filter);document.querySelectorAll('[data-filter]').forEach(b=>b.addEventListener('click',()=>{group=b.dataset.filter;document.querySelectorAll('[data-filter]').forEach(x=>x.classList.toggle('active',x===b));filter()}));
function show(){let src;if(scene){src='Images/'+heroes[active];document.querySelector('#title').textContent=heroNames[active]}else{const row=catalog[active];src=`Images/${row.id}-${view}.png`;document.querySelector('#title').textContent=row.name}large.src=src;large.alt=document.querySelector('#title').textContent;document.querySelector('#original').href=src;document.querySelector('.angles').style.visibility=scene?'hidden':'visible';document.querySelectorAll('[data-view]').forEach(b=>b.classList.toggle('active',b.dataset.view===view))}
document.querySelectorAll('[data-open]').forEach(b=>b.addEventListener('click',()=>{active=Number(b.dataset.open);view='front';scene=false;show();viewer.showModal()}));document.querySelectorAll('[data-scene]').forEach(b=>b.addEventListener('click',()=>{active=Number(b.dataset.scene);scene=true;show();viewer.showModal()}));
document.querySelectorAll('[data-view]').forEach(b=>b.addEventListener('click',()=>{view=b.dataset.view;show()}));document.querySelector('.close').addEventListener('click',()=>viewer.close());viewer.addEventListener('click',e=>{if(e.target===viewer)viewer.close()});document.addEventListener('keydown',e=>{if(viewer.open&&(e.key==='ArrowRight'||e.key==='ArrowLeft')){if(scene)active=(active+(e.key==='ArrowRight'?1:-1)+heroes.length)%heroes.length;else view=view==='front'?'rear':'front';show()}});filter();
</script></body></html>'''
    values = {'__COUNT__': str(len(catalog)), '__HEROCOUNT__': str(len(heroes)), '__HEROES__': hero_cards,
              '__FILTERS__': filters, '__CARDS__': ''.join(cards), '__SHEETS__': sheets,
              '__SOURCES__': source_links, '__JSON__': json.dumps(catalog, ensure_ascii=False).replace('</', '<\\/'),
              '__HEROJSON__': json.dumps(heroes), '__HERONAMES__': json.dumps(hero_names, ensure_ascii=False)}
    for key, value in values.items():
        document = document.replace(key, value)
    document = document.replace('Bộ mẫu môi trường 3D chờ duyệt', 'Bộ cảnh quan 3D')
    document = document.replace('Bản mẫu chờ bạn duyệt', 'Bộ nâng cấp cảnh quan')
    document = document.replace('Chưa đưa bộ mẫu mới vào game.', 'Bộ nguồn Blender và tài sản Unity đã tích hợp.')
    document = document.replace('Toàn bộ ảnh mẫu ở trên được render từ Blender. Ánh sáng và phản xạ là bản trình bày để duyệt hình dáng, vật liệu; chất lượng khi chạy trong game sẽ được kiểm tra ở bước tích hợp sau khi bạn duyệt.',
                                'Mô hình được dựng bằng Blender. Ảnh từng mẫu chụp từ Unity với vật liệu đã cài trong game; ảnh bối cảnh và cận cảnh Blender dùng để xem thêm cấu tạo. Ánh sáng studio và ánh sáng trên đảo có thể khác nhau.')
    document = document.replace('Mỗi mẫu có góc trước và góc sau.', 'Mỗi mẫu có hai góc chụp từ Unity.')
    (OUT / 'index.html').write_text(document, 'utf-8')


if __name__ == '__main__':
    catalog = json.loads((OUT / 'Catalog.json').read_text('utf-8'))
    report = validate(catalog)
    thumbnails()
    sheets = contacts(catalog)
    gallery(catalog, sheets)
    print('GALLERY_READY', len(catalog), 'models;', report['found_images'], '/', report['expected_images'], 'model images')
