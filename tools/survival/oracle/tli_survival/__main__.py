import argparse,json,sys
from pathlib import Path
from .engine import analyze,simulate,compare,SurvivalError
def pairs(items):
    result={}
    for k,v in items:
        if k in result:raise SurvivalError("Повторный ключ JSON: "+k)
        result[k]=v
    return result
def load(path):
    with Path(path).open("rb") as f:raw=f.read(1024*1024+1)
    if len(raw)>1024*1024:raise SurvivalError("JSON > 1 MiB")
    return json.loads(raw.decode("utf-8-sig"),object_pairs_hook=pairs)

def main(argv=None):
    p=argparse.ArgumentParser(description="TLI survival estimator")
    sub=p.add_subparsers(dest="cmd",required=True)
    a=sub.add_parser("analyze");a.add_argument("scenario");a.add_argument("--out")
    c=sub.add_parser("compare");c.add_argument("before");c.add_argument("after");c.add_argument("--out")
    s=sub.add_parser("simulate");s.add_argument("scenario");s.add_argument("--duration",type=float,required=True);s.add_argument("--interval",type=float,required=True);s.add_argument("--branch",choices=["blocked","unblocked"],default="unblocked");s.add_argument("--out")
    args=p.parse_args(argv)
    try:
        if args.cmd=="analyze":r=analyze(load(args.scenario))
        elif args.cmd=="compare":r=compare(load(args.before),load(args.after))
        else:r=simulate(load(args.scenario),duration=args.duration,interval=args.interval,branch=args.branch)
        text=json.dumps(r,ensure_ascii=False,indent=2,allow_nan=False)
        if args.out:
            with Path(args.out).open("x",encoding="utf-8") as f:f.write(text+"\n")
            print("Отчёт сохранён:",args.out)
        else:print(text)
        return 0
    except (ValueError,OSError,UnicodeError,RecursionError,OverflowError,TypeError) as exc:
        print("Ошибка:",exc,file=sys.stderr);return 2
if __name__=="__main__":sys.exit(main())
