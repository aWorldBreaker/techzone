import assert from 'node:assert/strict';
import { existsSync, mkdirSync, readFileSync, renameSync, statSync, writeFileSync } from 'node:fs';
import { DatabaseSync } from 'node:sqlite';

const [file, ...extraArgs] = process.argv.slice(2);
assert(file && extraArgs.length === 0 && statSync(file, { throwIfNoEntry: false })?.isFile(),
    'Dùng node scripts/import-demo-catalog.mjs <file SQLite demo đã seed>');

const catalog = JSON.parse(readFileSync(new URL('./demo-catalog.json', import.meta.url), 'utf8'));
const assets = new URL('../wwwroot/images/catalog-demo/', import.meta.url);
const assetPath = '/images/catalog-demo/';
const imageHosts = new Set(['i02.appmifile.com', 'dlcdnwebimgs.asus.com', 'resource.logitechg.com', 'images.samsung.com']);
const specFields = { Chip: 100, Ram: 50, Rom: 50, Pin: 50, ManHinh: 100, Camera: 100, CardDoHoa: 100, ThongSoKhac: 200 };
const normalize = value => value.normalize('NFC').trim().toLowerCase();
const textFits = (value, max) => typeof value === 'string' && value.trim().length > 0 && value.length <= max;
const isAmount = value => Number.isSafeInteger(value) && value >= 0 && value <= 1_000_000_000;
const keys = new Set();
const names = new Set();

assert(Array.isArray(catalog) && catalog.length > 0, 'Danh mục demo trống');
for (const product of catalog) {
    const { key, name, price, sale, stock, description, source, photos, specs, variants = [] } = product;
    assert(typeof key === 'string' && /^[a-z0-9-]{1,80}$/.test(key) && !keys.has(key), 'Mã sản phẩm trùng hoặc sai định dạng');
    assert(textFits(name, 200) && !names.has(normalize(name)), 'Tên sản phẩm trùng hoặc sai định dạng');
    keys.add(key);
    names.add(normalize(name));
    assert(isAmount(price) && price > 0 && (sale == null || (isAmount(sale) && sale > 0 && sale < price)), name);
    assert(Number.isInteger(stock) && stock >= 0 && stock <= 100_000, name);
    assert(textFits(description, 2000) && new URL(source).protocol === 'https:', name);
    assert(Array.isArray(photos) && photos.length > 0 && new Set(photos).size === photos.length, name);
    for (const photo of photos) {
        const url = new URL(photo);
        assert(url.protocol === 'https:' && imageHosts.has(url.host), photo);
    }
    assert(Object.keys(specs).length > 0, name);
    for (const [field, value] of Object.entries(specs)) assert(textFits(value, specFields[field]), name);
    assert(Array.isArray(variants), name);
    for (const { ram, storage, extra } of variants) {
        assert(textFits(ram, 50) && textFits(storage, 50) && isAmount(extra) && isAmount(price + extra), name);
    }
    if (variants.length) {
        assert(variants[0].extra === 0 && variants[0].ram === specs.Ram && variants[0].storage === specs.Rom, name);
    }
}

function imageType(bytes) {
    if (bytes.subarray(0, 8).equals(Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]))) return 'png';
    if (bytes.subarray(0, 3).equals(Buffer.from([255, 216, 255]))) return 'jpg';
    if (bytes.toString('ascii', 0, 4) === 'RIFF' && bytes.toString('ascii', 8, 12) === 'WEBP') return 'webp';
}

async function savePhoto(name, url) {
    for (const type of ['png', 'jpg', 'webp']) {
        const filename = name + '.' + type;
        const path = new URL(filename, assets);
        if (existsSync(path) && imageType(readFileSync(path)) === type) return assetPath + filename;
    }

    const response = await fetch(url, {
        headers: { 'User-Agent': 'TechZoneCatalogDemo/1.0', Accept: 'image/webp,image/png,image/jpeg' },
        redirect: 'error',
        signal: AbortSignal.timeout(25_000)
    });
    assert(response.ok && response.body, 'HTTP ' + response.status + ' khi tải ' + url);
    const chunks = [];
    let size = 0;
    for await (const chunk of response.body) {
        size += chunk.length;
        assert(size <= 3_000_000, 'Ảnh vượt 3 MB ' + url);
        chunks.push(chunk);
    }
    const image = Buffer.concat(chunks);
    const type = imageType(image);
    assert(type, 'Định dạng ảnh chưa hỗ trợ ' + url);
    const filename = name + '.' + type;
    const temporary = new URL(filename + '.' + process.pid + '.tmp', assets);
    writeFileSync(temporary, image);
    renameSync(temporary, new URL(filename, assets));
    return assetPath + filename;
}

const db = new DatabaseSync(file);
try {
    db.exec('PRAGMA busy_timeout = 8000');
    const categories = new Map(db.prepare('SELECT Slug, Id FROM Categories').all().map(x => [x.Slug, x.Id]));
    const brands = new Map(db.prepare('SELECT Ten, Id FROM Brands ORDER BY Id DESC').all().map(x => [normalize(x.Ten), x.Id]));
    for (const product of catalog) {
        assert(categories.has(product.category), 'Thiếu danh mục ' + product.category);
        assert(brands.has(normalize(product.brand)), 'Thiếu hãng ' + product.brand);
    }
    const addProduct = db.prepare(`
        INSERT INTO Products (Ten, MoTa, Gia, GiaKhuyenMai, CategoryId, BrandId, TonKho, LuotBan, DanhGiaTB, LaNoiBat, NgayTao)
        VALUES (?, ?, ?, ?, ?, ?, ?, 0, 0, ?, datetime('now'))`);
    const fields = Object.keys(specFields);
    const addSpecs = db.prepare('INSERT INTO ProductSpecs (ProductId, ' + fields.join(', ') + ') VALUES (?, ' +
        fields.map(() => '?').join(', ') + ')');
    const addPhoto = db.prepare('INSERT INTO ProductImages (ProductId, Url, LaAnhChinh, ThuTu) VALUES (?, ?, ?, ?)');
    const addVariant = db.prepare('INSERT INTO ProductVariants (ProductId, TenBienThe, Ram, Rom, GiaThem, TonKho) VALUES (?, ?, ?, ?, ?, ?)');

    mkdirSync(assets, { recursive: true });
    const jobs = catalog.flatMap(product => product.photos.map((url, i) => ({ product, url, i })));
    const saved = new Map(catalog.map(product => [product.key, []]));
    await Promise.all(Array.from({ length: 4 }, async () => {
        for (let job; (job = jobs.shift());) {
            const { product, url, i } = job;
            saved.get(product.key)[i] = await savePhoto(product.key + '-' + (i + 1), url);
        }
    }));

    db.exec('BEGIN IMMEDIATE');
    let added = 0;
    try {
        const existing = new Set(db.prepare('SELECT Ten FROM Products').all().map(row => normalize(row.Ten)));
        const images = new Set(db.prepare('SELECT Url FROM ProductImages WHERE Url LIKE ?').all(assetPath + '%').map(row => row.Url));
        for (const product of catalog) {
            const photos = saved.get(product.key);
            if (existing.has(normalize(product.name)) || photos.some(photo => images.has(photo))) continue;

            const { lastInsertRowid: id } = addProduct.run(product.name, product.description, product.price, product.sale ?? null,
                categories.get(product.category), brands.get(normalize(product.brand)), product.stock, Number(product.featured === true));
            addSpecs.run(id, ...fields.map(field => product.specs[field] ?? null));
            photos.forEach((photo, i) => addPhoto.run(id, photo, Number(i === 0), i));
            const variants = product.variants ?? [];
            variants.forEach(({ ram, storage, extra }, i) => {
                const stock = Math.floor(product.stock / variants.length) + Number(i < product.stock % variants.length);
                addVariant.run(id, ram + ' / ' + storage, ram, storage, extra, stock);
            });
            added++;
        }
        db.exec('COMMIT');
    } catch (error) {
        db.exec('ROLLBACK');
        throw error;
    }
    console.log('Đã thêm ' + added + ' sản phẩm. Đã có sẵn ' + (catalog.length - added) + '. Tổng ' +
        db.prepare('SELECT COUNT(*) AS total FROM Products').get().total + ' sản phẩm.');
} finally {
    db.close();
}
