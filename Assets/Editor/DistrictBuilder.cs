using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Margalla;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

public static class DistrictBuilder
{
    private const string ScenePath = "Assets/Scenes/CedarSector.unity";
    private static readonly Dictionary<string, Material> Palette = new();
    private static Transform parent;
    private static Material grass, pavement, road, curb, stripe, ivory, teak, dark, window, hedge, teal;
    private static Material[] stucco, flowers;
    private static GameObject tree, pavilion;

    [MenuItem("Margalla Drive/Rebuild Cedar Sector")]
    public static void CreateDistrict()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Scenes")) AssetDatabase.CreateFolder("Assets","Scenes");
        if (!AssetDatabase.IsValidFolder("Assets/Materials")) AssetDatabase.CreateFolder("Assets","Materials");
        if (!AssetDatabase.IsValidFolder("Assets/Terrain")) AssetDatabase.CreateFolder("Assets","Terrain");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        Palette.Clear();
        Random.InitState(481);
        MakePalette();
        SetAtmosphere();

        Layer("Terrain and skyline");
        Cube("Sector ground", new(0,-.23f,0),new(560,.4f,560),grass,true);
        Hills("Margalla foreground", -480,490,181,400,49,5, Buckle);
        Hills("Margalla upper ridge", -570,650,325,760,117,15, Buckle);
        Hills("Western ridge", -570,-215,-370,570,70,7, WestBuckle);
        Hills("Eastern foothills", 207,560,-320,450,60,19, WestBuckle);

        Layer("Streets and crossings");
        Streets();
        Layer("Sector blocks");
        for (int ix = 0; ix < 4; ix++)
        for (int iz = 0; iz < 4; iz++)
        {
            float x = ix * 80 - 120, z = iz * 80 - 120;
            if (ix == 2 && iz == 2) Park(x,z,"Cedar Common",false);
            else if (ix == 1 && iz == 3) Park(x,z,"Rain Garden",false);
            else if (ix == 3 && iz == 3) Park(x,z,"Hillview Garden",true);
            else if (ix == 1 && iz == 2) Nursery(x,z);
            else if ((ix == 1 && iz == 1) || (ix == 2 && iz == 1) || (ix == 3 && iz == 2))
                Market(x,z,ix == 1 ? "CEDAR ARCADE" : ix == 2 ? "SECTOR MARKET" : "HILLVIEW ROW");
            else Residential(x,z);
        }
        Layer("Street furniture");
        Streetscape();
        Boundary();
        Layer("Courier bays");
        var pickup = CourierBay(DriveGame.Pickup, new(-12.9f,0,48), -90,"CEDAR NURSERY");
        var delivery = CourierBay(DriveGame.Delivery, new(132,0,93.0f),0,"HILLVIEW GARDEN");
        Layer("Player");
        CreatePlayer(pickup,delivery);

        EditorSceneManager.SaveScene(scene, ScenePath);
        if (!System.Array.Exists(EditorBuildSettings.scenes, s => s.path == ScenePath)) EditorBuildSettings.scenes = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Append(EditorBuildSettings.scenes, new EditorBuildSettingsScene(ScenePath,true)));   // keep the other scenes and their order
        AssetDatabase.SaveAssets();
    }

    [MenuItem("Margalla Drive/Build Windows x64")]
    public static void BuildWindows()
    {
        PlayerSettings.companyName = "Cedar Sector Studio";
        PlayerSettings.productName = "Margalla Drive";
        PlayerSettings.bundleVersion = "1.0.0";
        PlayerSettings.defaultScreenWidth = 1280;
        PlayerSettings.defaultScreenHeight = 720;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.resizableWindow = true;
        PlayerSettings.runInBackground = true;
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone,ScriptingImplementation.Mono2x);
        QualitySettings.antiAliasing = 4;
        QualitySettings.shadowDistance = 117;
        QualitySettings.shadows = ShadowQuality.All;
        QualitySettings.shadowResolution = ShadowResolution.High;
        QualitySettings.shadowCascades = 4;
        QualitySettings.vSyncCount = 0;
        CreateDistrict();
        Directory.CreateDirectory("Builds/Windows");
        BuildReport report = BuildPipeline.BuildPlayer(new[] { ScenePath }, "Builds/Windows/MargallaDrive.exe",
            BuildTarget.StandaloneWindows64,BuildOptions.StrictMode);
        Debug.Log($"Windows x64 build {report.summary.result}, {report.summary.totalSize:N0} bytes");
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException("Windows build failed");
    }

    private static void MakePalette()
    {
        grass = Mat("Grass",0x788951);
        pavement = Mat("Paving",0xc1ae92);
        road = Mat("Road",0x455153);
        curb = Mat("Curbstone",0x9b9782);
        stripe = Mat("Lane ivory",0xe4daca);
        ivory = Mat("Limestone",0xdacfba);
        teak = Mat("Cedar",0x995b3e);
        dark = Mat("Basalt trim",0x252d31);
        window = Mat("Blue smoke glazing",0x45646e,.23f,.64f);
        hedge = Mat("Box hedge",0x627343);
        teal = Mat("Pavilion teal",0x236959);
        stucco = new[] { ivory, Mat("Warm sand",0xcaa37e), Mat("Rose plaster",0xc09076),
            Mat("Dusty sage",0xa6ac8a), Mat("Ochre plaster",0xcab38b) };
        flowers = new[] { Mat("Bougainvillea",0xc65975), Mat("Marigold",0xe0a850), Mat("Lavender",0xa58bbc) };
        Mat("Kestrel teal",0x168b7e,.3f,.66f);
        Mat("Rubber tread",0x222728);
        Mat("Machined alloy",0xb3c4c7,.4f,.5f);
        Mat("Ivory LEDs",0xf6ffe5,.05f,.7f,0xc3e5bc);
        Mat("Ruby tail lights",0xdc423b,.1f,.54f,0x9c2823);
        Mat("Warm bark",0x69513d);
        Mat("Canopy 0",0x527347);
        Mat("Canopy 1",0x68864b);
        Mat("Canopy 2",0x79964d);
        Mat("Canopy 3",0x90a154);
        Mat("Pickup mint",0x80e8ae,0,.35f,0x4bba80);
        Mat("Delivery amber",0xffc868,0,.35f,0xd79338);
        tree = Model("Sheesham");
        pavilion = Model("CourierPavilion");
    }

    private static Material Mat(string name, uint rgb, float metal = 0, float gloss = .25f, uint emission = 0)
    {
        if (Palette.TryGetValue(name,out Material saved)) return saved;
        string path = $"Assets/Materials/{name}.mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Standard"));
            AssetDatabase.CreateAsset(m,path);
        }
        m.color = Hex(rgb);
        m.SetFloat("_Metallic",metal);
        m.SetFloat("_Glossiness",gloss);
        if (emission != 0)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", Hex(emission) * .62f);
        }
        EditorUtility.SetDirty(m);
        Palette.Add(name,m);
        return m;
    }

    private static Color Hex(uint value) => new Color32((byte)(value>>16),(byte)(value>>8),(byte)value,255);

    private static void SetAtmosphere()
    {
        Layer("Lighting");
        var sun = new GameObject("Late afternoon sun",typeof(Light));
        sun.transform.SetParent(parent,false);
        sun.transform.rotation = Quaternion.Euler(42,-37,0);
        var light = sun.GetComponent<Light>();
        light.type = LightType.Directional;
        light.color = Hex(0xffe0b4);
        light.intensity = 1.29f;
        light.shadows = LightShadows.Soft;
        light.shadowStrength = .83f;
        RenderSettings.sun = light;
        string path = "Assets/Materials/Sector Sky.mat";
        Material sky = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (sky == null)
        {
            sky = new Material(Shader.Find("Skybox/Procedural"));
            AssetDatabase.CreateAsset(sky,path);
        }
        sky.SetColor("_SkyTint",Hex(0x9db7bf));
        sky.SetColor("_GroundColor",Hex(0xd3bda5));
        sky.SetFloat("_AtmosphereThickness",.85f);
        sky.SetFloat("_Exposure",1.13f);
        EditorUtility.SetDirty(sky);
        RenderSettings.skybox = sky;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = Hex(0xb9cbd5);
        RenderSettings.ambientEquatorColor = Hex(0x9aa69a);
        RenderSettings.ambientGroundColor = Hex(0x786a50);
        RenderSettings.ambientIntensity = .9f;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = Hex(0xb3c6c5);
        RenderSettings.fogStartDistance = 117;
        RenderSettings.fogEndDistance = 865;
    }

    private static float Buckle(float u, float v, float seed) =>
        Mathf.Pow(Mathf.Max(0,Mathf.Sin(v*Mathf.PI)),.8f) * (.44f + .44f * Mathf.PerlinNoise(u*9+seed,v*3)
            + .22f * Mathf.PerlinNoise(u*21+seed,v*9));

    private static float WestBuckle(float u, float v, float seed) => Buckle(v,u,seed);

    private static void Hills(string name, float x0,float x1,float z0,float z1,float height,float seed,
        Func<float,float,float,float> ridge)
    {
        const int resolution = 64;
        var vertices = new Vector3[(resolution+1)*(resolution+1)];
        var colors = new Color[vertices.Length];
        var indices = new int[resolution*resolution*6];
        for (int z=0; z<=resolution; z++)
        for (int x=0; x<=resolution; x++)
        {
            float u=x/(float)resolution, v=z/(float)resolution;
            float worldX=Mathf.Lerp(x0,x1,u), worldZ=Mathf.Lerp(z0,z1,v);
            float edge = Mathf.SmoothStep(0,1,(Mathf.Max(Mathf.Abs(worldX),Mathf.Abs(worldZ))-184)/67);
            float y = Mathf.Max(0,ridge(u,v,seed)) * height * edge - .08f;
            int i=z*(resolution+1)+x;
            vertices[i]=new(worldX,y,worldZ);
            float blend=Mathf.PerlinNoise(u*8+seed,v*7+seed);
            colors[i]=Color.Lerp(Hex(0x52664c).linear,Hex(seed>9 ? 0x82978fu : 0x7a8f63u).linear,blend);
            if (x==resolution || z==resolution) continue;
            int t=(z*resolution+x)*6, next=i+resolution+1;
            indices[t]=i; indices[t+1]=next; indices[t+2]=i+1;
            indices[t+3]=i+1; indices[t+4]=next; indices[t+5]=next+1;
        }
        string path=$"Assets/Terrain/{name}.asset";
        Mesh mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (mesh == null) { mesh=new Mesh(); AssetDatabase.CreateAsset(mesh,path); }
        mesh.Clear();
        mesh.vertices=vertices;
        mesh.triangles=indices;
        mesh.colors=colors;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
        var hills = new GameObject(name,typeof(MeshFilter),typeof(MeshRenderer));
        hills.transform.SetParent(parent,false);
        hills.GetComponent<MeshFilter>().sharedMesh=mesh;
        string matPath="Assets/Materials/Ridge colors.mat";
        Material mat=AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (mat==null)
        {
            mat=new Material(Shader.Find("Margalla/Ridge"));
            AssetDatabase.CreateAsset(mat,matPath);
        }
        hills.GetComponent<MeshRenderer>().sharedMaterial=mat;
        hills.isStatic=true;
    }

    private static void Streets()
    {
        for (int axis=0;axis<2;axis++)
        for (int lane=-2;lane<=2;lane++)
        {
            float line=lane*80;
            Cube("Asphalt",At(axis,line,-.036f,0),Size(axis,13.8f,.069f,333.8f),road,true);
            for (int along=-156;along<=156;along+=6)
            {
                if (DistanceToCrossing(along)<12) continue;
                Cube("Lane dash",At(axis,line,.011f,along),Size(axis,.113f,.012f,2.6f),stripe);
            }
            for (int block=-2;block<2;block++)
            {
                float middle=block*80+40;
                for (int side=-1;side<=1;side+=2)
                {
                    Cube("Footpath",At(axis,line+side*8.25f,.018f,middle),Size(axis,2.7f,.095f,66.2f),pavement);
                    Cube("Curb",At(axis,line+side*6.96f,.046f,middle),Size(axis,.16f,.12f,66.2f),curb);
                }
            }
            for (int crossing=-2;crossing<=2;crossing++)
            {
                if ((lane+crossing)%2!=0) continue;
                for (int across=-5;across<=5;across++)
                    Cube("Zebra crossing",At(axis,line+across*1.02f,.016f,crossing*80+9.15f),
                        Size(axis,.56f,.013f,2.85f),stripe);
            }
        }
    }

    private static float DistanceToCrossing(float x) => Mathf.Abs(x-Mathf.Round(x/80)*80);
    private static Vector3 At(int axis,float across,float y,float along) =>
        axis==0 ? new(across,y,along) : new(along,y,across);
    private static Vector3 Size(int axis,float width,float height,float length) =>
        axis==0 ? new(width,height,length) : new(length,height,width);

    private static void Residential(float x,float z)
    {
        for (int side=-1;side<=1;side+=2)
        for (int i=-1;i<=1;i++)
        {
            var center=new Vector3(x+i*20,0,z+side*21);
            Cube("Garden plot",center+Vector3.up*.023f,new(18,.105f,21),grass);
            House(center, side<0 ? 0 : 180, 11+Random.value*5, 6.7f+Random.value*4,
                9.1f+Random.value*3,stucco[Random.Range(0,stucco.Length)],false);
            Plant(center+new Vector3(6.3f,0,side*6.7f),Random.Range(.72f,1.2f));
            Cube("Boundary hedge",center+new Vector3(-5,.54f,side*8.7f),new(6.4f,1.08f,.6f),hedge,true);
            Cube("Walk to entrance",center+new Vector3(0,.085f,side*7.6f),new(2.2f,.085f,7),pavement);
        }
        for (int i=-1;i<=1;i++) Plant(new(x+i*16,0,z),Random.Range(.7f,1.2f));
    }

    private static void House(Vector3 center,float yaw,float width,float h,float depth, Material face,bool shop)
    {
        Transform context=parent;
        var building=new GameObject(shop ? "Arcade building" : "Courtyard home");
        building.transform.SetParent(context,false);
        building.transform.localPosition=center;
        building.transform.localRotation=Quaternion.Euler(0,yaw,0);
        parent=building.transform;
        Cube("Building mass",new(0,h*.5f,0),new(width,h,depth),face,true);
        Cube("Roof overhang",new(0,h+.07f,0),new(width+.48f,.24f,depth+.47f),ivory);
        for (int side=-1;side<=1;side+=2)
        {
            Cube("Parapet",new(0,h+.37f,side*depth*.5f),new(width+.21f,.46f,.22f),face);
            Cube("Parapet",new(side*width*.5f,h+.37f,0),new(.22f,.46f,depth+.21f),face);
            Cube("Side glazing",new(side*(width*.5f+.021f),h*.68f,0),new(.13f,h*.23f,depth*.46f),window);
            for (int level=0;level<2;level++)
            {
                float y=level==0 ? h*.27f : h*.68f;
                float front=side*(depth*.5f+.05f);
                Cube("Façade glazing",new(-width*.245f,y,front),new(width*.272f,h*.25f,.14f),window);
                Cube("Façade glazing",new(width*.245f,y,front),new(width*.272f,h*.25f,.14f),window);
                Cube("Window sill",new(0,y-h*.13f,front),new(width*.84f,.13f,.38f),ivory);
                for (int mullion=-1;mullion<=1;mullion+=2)
                    Cube("Window frame",new(mullion*width*.245f,y,front+side*.09f),new(.065f,h*.24f,.063f),dark);
            }
        }
        Cube("Entry portal",new(0,1.22f,-depth*.5f-.16f),new(1.44f,2.45f,.33f),teak);
        Cube("Entry canopy",new(0,2.57f,-depth*.5f-.64f),new(shop ? width*.93f : width*.43f,.2f,1.88f),
            shop ? teal : ivory);
        if (!shop)
        {
            Cube("Balcony slab",new(width*.19f,h*.54f,-depth*.5f-.63f),new(width*.52f,.21f,1.46f),ivory);
            Cube("Balcony rail",new(width*.19f,h*.54f+.65f,-depth*.5f-1.28f),new(width*.52f,.1f,.105f),dark);
            for (int i=0;i<9;i++) Cube("Balcony baluster",
                new(width*(-.057f+i*.061f),h*.54f+.36f,-depth*.5f-1.28f),new(.035f,.61f,.04f),dark);
        }
        parent=context;
    }

    private static void Market(float x,float z,string name)
    {
        Cube("Arcade plaza",new(x,.008f,z),new(63,.13f,61),pavement);
        for (int i=-1;i<=1;i++)
        {
            House(new(x+i*19,0,z),0,18,Random.Range(6.8f,10f),16,stucco[i+2],true);
            House(new(x+i*19,0,z+21),180,17,Random.Range(5.7f,9.1f),11,stucco[i+1],true);
            Plant(new(x+i*21,0,z-20),1.06f);
        }
        TextSign(name,new(x,3.02f,z-8.3f),0,.44f,ivory.color);
        for (int i=-1;i<=1;i++) Bench(new(x+i*16,.07f,z-24),0);
    }

    private static void Park(float x,float z,string name,bool delivery)
    {
        Cube("Park lawn",new(x,.014f,z),new(62,.1f,62),grass);
        Cube("Long garden path",new(x,.077f,z),new(4,.09f,62),pavement);
        Cube("Garden promenade",new(x,.075f,z),new(61,.087f,5),pavement);
        for (int i=-2;i<=2;i++)
        for (int j=-2;j<=2;j++)
        {
            if (i==0 || j==0) continue;
            Plant(new(x+i*10+Random.Range(-1.8f,1.8f),0,z+j*11),Random.Range(.8f,1.56f));
        }
        for (int i=-2;i<=2;i++)
        {
            Bench(new(x+i*9,.06f,z-4.9f),180);
            Planter(new(x+i*10,0,z+5),flowers[(i+2)%3]);
        }
        if (delivery)
        {
            Signboard(name,new(x-16,0,z-12),0);
            Cube("Community planter",new(x+16,.53f,z+15),new(9,1.06f,5),ivory,true);
            Cube("Garden soil",new(x+16,1.07f,z+15),new(8.55f,.084f,4.55f),hedge);
            for (int j=-2;j<=2;j++) Flower(new(x+16+j*1.5f,1.26f,z+15),flowers[j==0 ? 2 : 0]);
        }
        else
        {
            Signboard(name,new(x+6,0,z-26),0);
            var fountain = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            fountain.name="Limestone fountain basin";
            fountain.transform.SetParent(parent,false);
            fountain.transform.localPosition=new(x+12,.34f,z+13);
            fountain.transform.localScale=new(8,.34f,8);
            fountain.GetComponent<Renderer>().sharedMaterial=ivory;
            fountain.isStatic=true;
            var water=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            water.name="Still blue water";
            water.transform.SetParent(parent,false);
            water.transform.localPosition=new(x+12,.69f,z+13);
            water.transform.localScale=new(7.3f,.028f,7.3f);
            water.GetComponent<Renderer>().sharedMaterial=Mat("Fountain water",0x549394,.18f,.76f);
            Object.DestroyImmediate(water.GetComponent<Collider>());
        }
    }

    private static void Nursery(float x,float z)
    {
        Cube("Nursery yard",new(x,.011f,z),new(59,.09f,62),pavement);
        House(new(x-15,0,z+12),90,18,4.6f,12,stucco[3],true);
        Signboard("CEDAR NURSERY",new(x-7,0,z-11),90);
        for (int row=-1;row<=1;row++)
        for (int i=-2;i<=2;i++)
            Planter(new(x+6+i*5.2f,0,z+row*5.8f-8),flowers[(i+2)%3]);
        for (int i=-2;i<=2;i++) Plant(new(x+i*10,0,z+23),1.05f);
        Bench(new(x+23,.04f,z-10),90);
    }

    private static void Streetscape()
    {
        for (int axis=0;axis<2;axis++)
        for (int lane=-2;lane<=2;lane++)
        for (int block=-2;block<2;block++)
        {
            float line=lane*80, middle=block*80+40;
            Lamp(At(axis,line+8.1f,0,middle-11),axis==0 ? 0 : 90);
            Lamp(At(axis,line-8.1f,0,middle+11),axis==0 ? 180 : -90);
            for (int side=-1;side<=1;side+=2)
            {
                if (lane==0 && axis==0 && block==0 && side==-1) continue;
                if (lane==1 && axis==1 && block==1 && side==1) continue;
                Plant(At(axis,line+side*10,0,middle-23),Random.Range(.75f,1.05f));
                if ((block+lane)%2==0) Planter(At(axis,line+side*9.3f,0,middle+22),flowers[1]);
            }
        }

        Signboard("CEDAR SECTOR",new(-10.55f,0,-12),0);
        Signboard("NURSERY  /  HILLVIEW",new(9.7f,0,12),0);
        for (int i=-5;i<=5;i++)
        {
            Plant(new(i*29,0,179+Random.Range(0,9)),Random.Range(.95f,1.55f));
            Plant(new(i*29,0,-180-Random.Range(0,9)),Random.Range(.85f,1.38f));
            Plant(new(-185-Random.Range(0,8),0,i*29),1.25f);
            Plant(new(185+Random.Range(0,8),0,i*29),1.25f);
        }
    }

    private static void Boundary()
    {
        for (int axis=0;axis<2;axis++)
        for (int side=-1;side<=1;side+=2)
        {
            Cube("Scenic stone wall",At(axis,side*194,.38f,0),Size(axis,.48f,.76f,388),ivory,true);
            Cube("Wall coping",At(axis,side*194,.8f,0),Size(axis,.59f,.13f,388),curb);
            for (int i=-9;i<=9;i++)
                Cube("Stone pier",At(axis,side*194,.46f,i*20),Size(axis,.78f,.92f,.78f),ivory);
        }
    }

    private static void Lamp(Vector3 p,float rotation)
    {
        Vector3 reach=Quaternion.Euler(0,rotation,0)*Vector3.left*.65f;
        Cube("Lamp base",p+Vector3.up*.24f,new(.36f,.48f,.36f),dark);
        Cube("Lamp pole",p+Vector3.up*2.6f,new(.13f,5.2f,.13f),dark);
        Cube("Lamp arm",p+Vector3.up*5.16f+reach*.5f,
            Mathf.Abs(reach.x)>.5f ? new(.88f,.12f,.12f) : new(.12f,.12f,.88f),dark);
        Cube("Lamp lens",p+Vector3.up*5.07f+reach,new(.34f,.105f,.37f),Palette["Ivory LEDs"]);
    }

    private static void Bench(Vector3 p,float yaw)
    {
        Quaternion turn=Quaternion.Euler(0,yaw,0);
        Cube("Bench seat",p+Vector3.up*.46f,new(2.05f,.14f,.59f),teak,false,turn);
        Cube("Bench back",p+turn*new Vector3(0,.79f,.22f),new(2.05f,.29f,.1f),teak,false,turn);
        for (int i=-1;i<=1;i+=2)
            Cube("Bench leg",p+turn*new Vector3(i*.78f,.22f,0),new(.12f,.44f,.46f),dark,false,turn);
    }

    private static void Planter(Vector3 p,Material flower)
    {
        Cube("Planter",p+Vector3.up*.29f,new(2.1f,.58f,1.29f),ivory,true);
        Cube("Planter foliage",p+Vector3.up*.67f,new(1.93f,.38f,1.13f),hedge);
        for (int i=-1;i<=1;i++) Flower(p+new Vector3(i*.53f,.85f,i*.14f),flower);
    }

    private static void Flower(Vector3 p,Material flower)
    {
        var bloom=GameObject.CreatePrimitive(PrimitiveType.Sphere);
        bloom.name="Flower cluster";
        bloom.transform.SetParent(parent,false);
        bloom.transform.localPosition=p;
        bloom.transform.localScale=new(.43f,.23f,.38f);
        bloom.GetComponent<Renderer>().sharedMaterial=flower;
        Object.DestroyImmediate(bloom.GetComponent<Collider>());
        bloom.isStatic=true;
    }

    private static Transform CourierBay(Vector3 lane,Vector3 booth,float yaw,string caption)
    {
        bool pickup=lane.x<0;
        var material=Palette[pickup ? "Pickup mint" : "Delivery amber"];
        Quaternion rotation=Quaternion.Euler(0,yaw,0);
        for (int side=-1;side<=1;side+=2)
        {
            Cube("Courier bay sides",lane+rotation*new Vector3(0,-.073f,side*1.7f),new(9.3f,.025f,.122f),material,false,rotation);
            Cube("Courier bay ends",lane+rotation*new Vector3(side*4.65f,-.073f,0),new(.12f,.025f,3.44f),material,false,rotation);
        }
        GameObject stand=Place(pavilion,booth,rotation,1);
        var collider=stand.AddComponent<BoxCollider>();
        collider.center=new(0,1.33f,0);
        collider.size=new(5,2.66f,2.45f);
        TextSign(caption,booth+rotation*new Vector3(0,2.77f,-1.76f),yaw,.25f,Color.white);
        var beacon=Cube("Courier navigation beacon",lane+Vector3.up*2.5f,new(.83f,.83f,.83f),material);
        beacon.isStatic=false;
        beacon.transform.rotation=Quaternion.Euler(30,45,30);
        return beacon.transform;
    }

    private static void Signboard(string caption,Vector3 p,float yaw)
    {
        Quaternion rotation=Quaternion.Euler(0,yaw,0);
        Cube("Wayfinding post",p+Vector3.up*.88f,new(.17f,1.8f,.17f),dark);
        Cube("Wayfinding sign",p+Vector3.up*1.92f,new(4.8f,.63f,.16f),teal,false,rotation);
        TextSign(caption,p+rotation*new Vector3(0,1.92f,-.099f),yaw,.25f,ivory.color);
    }

    private static void TextSign(string caption,Vector3 p,float yaw,float size,Color color)
    {
        var go=new GameObject(caption,typeof(TextMesh));
        go.transform.SetParent(parent,false);
        go.transform.SetLocalPositionAndRotation(p,Quaternion.Euler(0,yaw,0));
        TextMesh text=go.GetComponent<TextMesh>();
        text.text=caption;
        text.anchor=TextAnchor.MiddleCenter;
        text.alignment=TextAlignment.Center;
        text.fontSize=72;
        text.characterSize=size*.135f;
        text.fontStyle=FontStyle.Bold;
        text.color=color;
    }

    private static void CreatePlayer(Transform pickup,Transform delivery)
    {
        var car=new GameObject("Kestrel S1 controller",typeof(Rigidbody),typeof(BoxCollider));
        car.transform.SetParent(parent,false);
        car.transform.position=DriveGame.StartPoint;
        car.layer=2;
        var chassis=car.GetComponent<Rigidbody>();
        chassis.mass=1250;
        chassis.interpolation=RigidbodyInterpolation.Interpolate;
        chassis.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;
        chassis.constraints=RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        var box=car.GetComponent<BoxCollider>();
        box.center=new(0,.72f,0);
        box.size=new(2.01f,1.44f,4.42f);
        var rubber=new PhysicsMaterial("Chassis contact") { dynamicFriction=0,staticFriction=0,
            frictionCombine=PhysicsMaterialCombine.Minimum,bounciness=0 };
        const string path="Assets/Materials/Chassis Contact.asset";
        var existing=AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
        if (existing==null) AssetDatabase.CreateAsset(rubber,path);
        else { Object.DestroyImmediate(rubber); rubber=existing; }
        box.sharedMaterial=rubber;

        GameObject visual=Place(Model("KestrelS1"),DriveGame.StartPoint,Quaternion.identity,1);
        visual.transform.SetParent(car.transform,true);
        var marker=visual.GetComponentsInChildren<Transform>().First(t=>t.name=="FrontMarker");
        if (car.transform.InverseTransformPoint(marker.position).z<0)
            visual.transform.localRotation=Quaternion.Euler(0,180,0);
        foreach (Transform item in visual.GetComponentsInChildren<Transform>())
        {
            item.gameObject.isStatic=false;
            item.gameObject.layer=2;
        }
        var view=new GameObject("Chase camera",typeof(Camera),typeof(AudioListener));
        view.transform.SetParent(parent,false);
        view.tag="MainCamera";
        var camera=view.GetComponent<Camera>();
        camera.farClipPlane=960;
        camera.nearClipPlane=.075f;
        camera.fieldOfView=62;
        var game=car.AddComponent<DriveGame>();
        game.car=chassis;
        game.model=visual.transform;
        game.chaseCamera=camera;
        game.pickupBeacon=pickup;
        game.deliveryBeacon=delivery;
        game.engine=car.AddComponent<AudioSource>();
        game.engine.playOnAwake=false;
        delivery.gameObject.SetActive(false);
    }

    private static void Plant(Vector3 position,float scale) =>
        Place(tree,position,Quaternion.Euler(0,Random.Range(0,360),0),scale);

    private static GameObject Model(string name) => AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Art/{name}.fbx");

    private static GameObject Place(GameObject asset,Vector3 position,Quaternion rotation,float scale)
    {
        var instance=(GameObject)PrefabUtility.InstantiatePrefab(asset,parent);
        instance.transform.SetLocalPositionAndRotation(position,rotation);
        instance.transform.localScale=Vector3.one*scale;
        foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>())
        {
            renderer.sharedMaterials=renderer.sharedMaterials.Select(m =>
                m != null && Palette.TryGetValue(m.name,out Material output) ? output : ivory).ToArray();
            renderer.gameObject.isStatic=true;
        }
        return instance;
    }

    private static void Layer(string name) => parent=new GameObject(name).transform;

    private static GameObject Cube(string name,Vector3 position,Vector3 scale,Material material,
        bool solid=false,Quaternion rotation=default)
    {
        GameObject obj=GameObject.CreatePrimitive(PrimitiveType.Cube);
        obj.name=name;
        obj.transform.SetParent(parent,false);
        obj.transform.SetLocalPositionAndRotation(position,rotation==default ? Quaternion.identity : rotation);
        obj.transform.localScale=scale;
        obj.GetComponent<Renderer>().sharedMaterial=material;
        if (!solid) Object.DestroyImmediate(obj.GetComponent<Collider>());
        obj.isStatic=true;
        return obj;
    }
}
