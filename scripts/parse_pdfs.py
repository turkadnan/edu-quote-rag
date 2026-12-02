import json
import glob
import os
import pymupdf
import pymupdf4llm

os.makedirs("docs/processed", exist_ok=True)
output_chunks = []

pdf_files = sorted(glob.glob("docs/brochures/*.pdf"))
if not pdf_files:
    print("HATA: docs/brochures/ klasöründe PDF bulunamadı!")
    exit(1)

for pdf_path in pdf_files:
    filename = os.path.basename(pdf_path)
    print(f"İşleniyor: {filename}...")
    
    # Dosya adından okul metadata'sını çıkar
    lower_name = filename.lower()
    if "english" in lower_name or "ep" in lower_name:
        school_name, year = "English Path", 2025
    elif "lsi" in lower_name:
        school_name, year = "LSI Education", 2025
    else:
        school_name, year = "Positively Languages", 2027

    # Sayfa sayfa Markdown tablo çıkarımı (Citation için sayfa numarası korunur)
    page_chunks = pymupdf4llm.to_markdown(pdf_path, page_chunks=True)
    
    for idx, page in enumerate(page_chunks, start=1):
        text = page["text"].strip()
        if len(text) < 40:  # Boş veya kapak sayfalarını atla
            continue
            
        page_num = page.get("metadata", {}).get("page_number") or (page.get("metadata", {}).get("page", idx - 1) + 1)
        output_chunks.append({
            "schoolName": school_name,
            "priceListYear": year,
            "sourceFile": filename,
            "pageNumber": page_num,
            "markdownContent": text
        })

out_path = "docs/processed/brochure_pages.json"
with open(out_path, "w", encoding="utf-8") as f:
    json.dump(output_chunks, f, ensure_ascii=False, indent=2)

print(f"Tamamlandı! Toplam {len(output_chunks)} sayfa '{out_path}' dosyasına kaydedildi.")