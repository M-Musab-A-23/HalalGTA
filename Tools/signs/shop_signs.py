"""Signboards for the shops of the map: 64 made-up names in Urdu and English, one sheet
(4 columns x 16 rows of 512 x 128). Only the lettering, white on black: the facade shader
(Assets/Shaders/Facade.shader) gives each board its colour and lights it at night.

    python Tools/signs/shop_signs.py
"""
import os

from PIL import Image

import sheet

COLS, ROWS, W, H = 4, 16, 512, 128
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Assets", "Art", "Signs", "ShopSigns.png")

SHOPS = [
    ("Gulfishan Bakers", "گلفشاں بیکرز"), ("Noor Pharmacy", "نور فارمیسی"), ("Sitara Tailors", "ستارہ ٹیلرز"), ("Kitab Ghar", "کتاب گھر"),
    ("Margalla Sweets", "مارگلہ سویٹس"), ("Bilal General Store", "بلال جنرل اسٹور"), ("Chinar Cloth House", "چنار کلاتھ ہاؤس"), ("Shaheen Electronics", "شاہین الیکٹرونکس"),
    ("Zaitoon Restaurant", "زیتون ریسٹورنٹ"), ("Hunza Dry Fruit", "ہنزہ ڈرائی فروٹ"), ("Roshni Opticians", "روشنی آپٹیشنز"), ("Sabz Bagh Vegetables", "سبز باغ سبزی فروش"),
    ("Mehran Hardware", "مہران ہارڈویئر"), ("Pakeeza Dairy", "پاکیزہ ڈیری"), ("Hilal Shoes", "ہلال شوز"), ("Fajr Tea House", "فجر چائے خانہ"),
    ("Khushbu Perfumes", "خوشبو پرفیومز"), ("Sehat Clinic", "صحت کلینک"), ("Dastarkhwan", "دسترخوان"), ("Qalam Stationers", "قلم اسٹیشنرز"),
    ("Anarkali Bangles", "انارکلی چوڑیاں"), ("Himmat Cycles", "ہمت سائیکل"), ("Barkat Rice", "برکت رائس"), ("Tandoor-e-Khas", "تندورِ خاص"),
    ("Gul Flowers", "گل فلاورز"), ("Safa Laundry", "صفا لانڈری"), ("Raahat Furniture", "راحت فرنیچر"), ("Aabshar Water", "آبشار واٹر"),
    ("Ilm Academy", "علم اکیڈمی"), ("Moti Jewellers", "موتی جیولرز"), ("Zauq Kebab House", "ذوق کباب ہاؤس"), ("Naya Mobile Centre", "نیا موبائل سینٹر"),
    ("Subh Naashta", "صبح ناشتہ"), ("Waqt Watches", "وقت واچز"), ("Dehqan Seeds", "دہقان سیڈز"), ("Bachpan Toys", "بچپن ٹوائز"),
    ("Usman Autos", "عثمان آٹوز"), ("Mithas Ice Cream", "مٹھاس آئس کریم"), ("Hunar Handicrafts", "ہنر دستکاری"), ("Saya Umbrellas", "سایہ چھتریاں"),
    ("Neelam Fabrics", "نیلم فیبرکس"), ("Shifa Medical Store", "شفا میڈیکل اسٹور"), ("Tameer Paints", "تعمیر پینٹس"), ("Ujala Lights", "اجالا لائٹس"),
    ("Zeera Spices", "زیرہ مصالحہ جات"), ("Kohsar Travels", "کوہسار ٹریولز"), ("Naqsh Printers", "نقش پرنٹرز"), ("Pehchan Photos", "پہچان فوٹو"),
    ("Dost Barber Shop", "دوست باربر شاپ"), ("Shehad Honey", "شہد گھر"), ("Falak Carpets", "فلک کارپٹس"), ("Amanat Grocers", "امانت گروسرز"),
    ("Chaman Fruit", "چمن فروٹ"), ("Sukoon Mattress", "سکون میٹریس"), ("Garam Naan", "گرم نان"), ("Taleem Books", "تعلیم بکس"),
    ("Mashal Gas Fitting", "مشعل گیس فٹنگ"), ("Resham Boutique", "ریشم بوتیک"), ("Sadaf Crockery", "صدف کراکری"), ("Azm Computers", "عزم کمپیوٹرز"),
    ("Lazzat Biryani", "لذت بریانی"), ("Hawa Fans", "ہوا فینز"), ("Zamzama Juice", "زمزمہ جوس"), ("Umeed Welfare Shop", "امید ویلفیئر شاپ"),
]


def main():
    assert len(SHOPS) == COLS * ROWS and len({s[0] for s in SHOPS}) == len(SHOPS)
    cells = "".join("<div><p dir='rtl' lang='ur'><span>%s</span></p><i>%s</i></div>" % (ur, en) for en, ur in SHOPS)
    style = ("body{background:#000;display:grid;grid-template-columns:repeat(%d,%dpx);grid-auto-rows:%dpx}"
             "div{height:%dpx;overflow:hidden;color:#fff;text-align:center;padding:0 14px}"
             "p{font:700 50px/74px Urdu;white-space:nowrap;height:74px}"
             "i{display:block;font:italic 600 34px/44px Latin;font-style:normal;white-space:nowrap;letter-spacing:.5px}" % (COLS, W, H, H))
    script = ("<script>document.fonts.ready.then(()=>{for(const e of document.querySelectorAll('p,i')){"
              "let s=parseFloat(getComputedStyle(e).fontSize);while(e.scrollWidth>e.clientWidth&&s>12){s-=1;e.style.fontSize=s+'px'}}})</script>")
    out = os.path.abspath(OUT)
    sheet.picture(cells + script, style, COLS * W, ROWS * H + 200, out)
    img = Image.open(out).convert("L").crop((0, 0, COLS * W, ROWS * H))
    img.save(out, optimize=True)
    print("SHOP SIGNS", img.size, os.path.getsize(out), "bytes")


main()
