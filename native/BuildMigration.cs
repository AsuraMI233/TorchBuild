using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
namespace TorchBuild {
static class BuildMigration {
    public static Build UpgradeBuild(object raw,Catalog d){
        var obj=raw as Dictionary<string,object>;
        if(obj==null)throw new InvalidDataException("Ожидался объект билда.");
        int version=obj.ContainsKey("version")?Convert.ToInt32(obj["version"]):1;
        if(version<1||version>3)throw new InvalidDataException("Неизвестная версия билда.");
        if(version<3){
            obj["baseMode"]="legacyManual";
            var skills=obj.ContainsKey("skills")?((IEnumerable)obj["skills"]).Cast<object>().ToList():new List<object>();
            if(skills.Count>8)throw new InvalidDataException("Неверное число навыков.");
            while(skills.Count<9)skills.Add(null);
            foreach(var value in skills){
                var skill=value as Dictionary<string,object>;
                if(skill==null)continue;
                var links=new object[5];
                var old=skill.ContainsKey("links")?((IEnumerable)skill["links"]).Cast<object>().ToArray():new object[0];
                if(old.Length>5)throw new InvalidDataException("Слишком много поддержек.");
                for(int i=0;i<old.Length;i++){
                    string name=old[i] as string;
                    var def=d.mechanics.Find(name);
                    if(def==null)throw new InvalidDataException("Неизвестная поддержка "+name);
                    links[i]=new Dictionary<string,object>{{"id",def.id},{"level",null}};
                }
                skill["links"]=links;
            }
            obj["skills"]=skills;obj["version"]=3;
        }
        var build=Storage.Json.ConvertToType<Build>(obj);
        if(build==null||!build.Check(d))throw new InvalidDataException("Неверная структура билда.");
        return build;
    }
    public static Library ReadLibrary(string text,Catalog d){
        var raw=Storage.Json.DeserializeObject(text) as Dictionary<string,object>;
        if(raw==null||!raw.ContainsKey("builds"))throw new InvalidDataException("Неверная библиотека.");
        var lib=new Library();
        foreach(var b in (IEnumerable)raw["builds"])lib.builds.Add(UpgradeBuild(b,d));
        lib.current=raw.ContainsKey("current")?Convert.ToInt32(raw["current"]):0;
        if(lib.current<0||lib.builds.Count>0&&lib.current>=lib.builds.Count)throw new InvalidDataException("Неверный текущий билд.");
        return lib;
    }
}
}
