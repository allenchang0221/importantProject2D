# 把所有 qXX.py 的題目合併成 questionText.json（含不斷行空白處理）
import json,re,glob
pat=re.compile(r'(\d) (?=(?:m|k|M|μ)?(?:A|V|Ω|W|mA|kΩ|MΩ)|mA/V|伏)')
def fix(t):
    t=pat.sub('\\1\u00a0',t)
    return t.replace(' = ','\u00a0=\u00a0')
allq=[]
for f in sorted(glob.glob('q*.py')):
    g={}; exec(open(f,encoding='utf-8').read(),g); allq+=g['Q']
out={"questions":[]}
for x in allq:
    out["questions"].append({"id":x["id"],"stem":fix(x["stem"]),"options":[fix(o) for o in x["options"]],
        "figure": x["id"] if x["figure"] else "",
        "optionFigures": [x["id"]+"_"+k for k in "ABCD"] if x.get("optfig") or x.get("optionFigures") else [],
        "source": x["source"]})
json.dump(out,open('/mnt/user-data/outputs/questionText.json','w',encoding='utf-8'),ensure_ascii=False,indent=1)
print(len(out["questions"]))
