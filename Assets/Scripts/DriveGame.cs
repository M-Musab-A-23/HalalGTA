using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Margalla
{
    public sealed class DriveGame : MonoBehaviour
    {
        public static readonly Vector3 StartPoint = new(-3.6f, .09f, -27f);
        public static readonly Vector3 Pickup = new(-4.7f, .09f, 48f);
        public static readonly Vector3 Delivery = new(132f, .09f, 84.5f);

        public Rigidbody car;
        public Transform model;
        public Camera chaseCamera;
        public Transform pickupBeacon;
        public Transform deliveryBeacon;
        public AudioSource engine;

        private Transform[] wheels;
        private Quaternion[] wheelRest;
        private Vector3 cameraVelocity;
        private Vector3 lookPoint;
        private float wheelAngle, steering, speed, elapsed, noticeTimer;
        private int cameraMode, trips, stage;
        private bool paused, mapOpen, muted;
        private string notice = "";
        private Texture2D districtMap;
        private GUIStyle title, label, small, large, button;
        private static readonly Color Ink = new(.041f, .088f, .095f, .96f);
        private static readonly Color Deep = new(.063f, .137f, .138f, .94f);
        private static readonly Color Paper = new(.93f, .97f, .88f);
        private static readonly Color Dim = new(.62f, .76f, .72f);
        private static readonly Color Mint = new(.53f, .91f, .71f);
        private static readonly Color Amber = new(1f, .77f, .41f);
        private Vector3 Target => stage == 1 ? Delivery : Pickup;
        private bool CanInteract
        {
            get
            {
                if (stage >= 2 || speed >= 3.6f) return false;
                Vector3 offset = car.position - Target;
                float along = stage == 0 ? Mathf.Abs(offset.z) : Mathf.Abs(offset.x);
                float across = stage == 0 ? Mathf.Abs(offset.x) : Mathf.Abs(offset.z);
                return along <= 4.65f && across <= 1.7f;
            }
        }
        private float throttle, turn;
        private bool brake, testing;

        private void Awake()
        {
            Application.targetFrameRate = 60;
            wheels = model.GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith("Wheel_")).ToArray();
            wheelRest = wheels.Select(wheel => wheel.localRotation).ToArray();
            districtMap = MakeMap();
            AudioClip loop = AudioClip.Create("Electric drivetrain", 22050, 1, 22050, false);
            float[] sound = new float[22050];
            for (int i = 0; i < sound.Length; i++)
            {
                float phase = i * Mathf.PI * 2 / sound.Length;
                sound[i] = .20f * Mathf.Sin(46 * phase) + .075f * Mathf.Sin(92 * phase) + .026f * Mathf.Sin(138 * phase);
            }
            loop.SetData(sound, 0);
            engine.clip = loop;
            engine.loop = true;
            engine.volume = 0;
            engine.Play();
            ResetCar(false);
            string[] args = Environment.GetCommandLineArgs();
            int testIndex = Array.IndexOf(args, "-margalla-smoke");
            if (testIndex >= 0 && testIndex + 1 < args.Length)
            {
                testing = true;
                StartCoroutine(Smoke(args[testIndex + 1]));
            }
        }

        private void OnDestroy()
        {
            Time.timeScale = 1;
            Destroy(districtMap);
            Destroy(engine.clip);
        }

        private void Update()
        {
            if (!testing)
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    if (mapOpen) mapOpen = false;
                    else SetPause(!paused);
                }
                if (paused) return;
                if (Input.GetKeyDown(KeyCode.M)) mapOpen = !mapOpen;
                if (Input.GetKeyDown(KeyCode.V)) cameraMode = 1 - cameraMode;
                if (Input.GetKeyDown(KeyCode.R)) ResetCar(true);
                if (Input.GetKeyDown(KeyCode.N)) muted = !muted;
                if (Input.GetKeyDown(KeyCode.E)) Interact();
                if (Input.GetKeyDown(KeyCode.Tab) && stage == 2) Replay();
                throttle = Axis(KeyCode.W, KeyCode.S, KeyCode.UpArrow, KeyCode.DownArrow);
                turn = Axis(KeyCode.D, KeyCode.A, KeyCode.RightArrow, KeyCode.LeftArrow);
                brake = Input.GetKey(KeyCode.Space) || mapOpen;
                if (mapOpen) { throttle = 0; turn = 0; }
            }

            speed = new Vector2(car.linearVelocity.x, car.linearVelocity.z).magnitude * 3.6f;
            if (stage == 1) elapsed += Time.deltaTime;
            if (noticeTimer > 0) noticeTimer -= Time.deltaTime;
            engine.pitch = Mathf.Lerp(.68f,1.8f, speed / 96f);
            engine.volume = Mathf.MoveTowards(engine.volume, muted ? 0 : .067f + speed * .0022f, Time.deltaTime);
            pickupBeacon.gameObject.SetActive(stage == 0);
            deliveryBeacon.gameObject.SetActive(stage == 1);
            Transform beacon = stage == 0 ? pickupBeacon : deliveryBeacon;
            if (stage < 2)
            {
                beacon.Rotate(0, 35 * Time.deltaTime, 0);
                Vector3 position = beacon.position;
                position.y = 2.65f + Mathf.Sin(Time.time * 2.5f) * .23f;
                beacon.position = position;
            }
            if (Mathf.Abs(car.position.x) > 261 || Mathf.Abs(car.position.z) > 261 || car.position.y < -4)
                ResetCar(true);
        }

        private static float Axis(KeyCode positive, KeyCode negative, KeyCode altPositive, KeyCode altNegative)
        {
            return (Input.GetKey(positive) || Input.GetKey(altPositive) ? 1 : 0)
                 - (Input.GetKey(negative) || Input.GetKey(altNegative) ? 1 : 0);
        }

        private void FixedUpdate()
        {
            Vector3 forward = car.rotation * Vector3.forward;
            Vector3 right = car.rotation * Vector3.right;
            Vector3 velocity = car.linearVelocity;
            float along = Vector3.Dot(velocity, forward);
            float across = Vector3.Dot(velocity, right);
            if (!Physics.Raycast(car.position + Vector3.up * .35f, Vector3.down, 1.04f, 1, QueryTriggerInteraction.Ignore))
                return;

            float dt = Time.fixedDeltaTime;
            bool reversingDirection = throttle != 0 && Mathf.Abs(along) > .75f && Mathf.Sign(throttle) != Mathf.Sign(along);
            float targetSpeed = throttle >= 0 ? 25 : -7;
            float nextAlong = brake || reversingDirection
                ? Mathf.MoveTowards(along, 0, 16.5f * dt)
                : throttle != 0
                    ? Mathf.MoveTowards(along, targetSpeed, (along > 14 ? 3.8f : 7.6f) * dt)
                    : Mathf.MoveTowards(along, 0, 2.1f * dt);
            steering = Mathf.MoveTowards(steering, turn, dt * 4.7f);
            float grip = brake ? 3.9f : 10f;
            float wheelbase = Mathf.Lerp(2.8f, 4.6f, Mathf.Abs(along) / 25);
            float yaw = steering * Mathf.Atan(along / wheelbase) * 53f * dt;
            // Velocity is integrated by the rigidbody so the chassis respects world collisions.
            car.MoveRotation(Quaternion.AngleAxis(yaw, Vector3.up) * car.rotation);
            car.linearVelocity = forward * nextAlong + right * (across * Mathf.Exp(-grip * dt)) + Vector3.up * velocity.y;
            wheelAngle = Mathf.Repeat(wheelAngle + along * dt * Mathf.Rad2Deg / .365f, 360f);
            for (int i = 0; i < wheels.Length; i++)
            {
                float angle = wheels[i].name.StartsWith("Wheel_F") ? steering * 30 : 0;
                Vector3 localUp = wheels[i].parent.InverseTransformDirection(Vector3.up);
                Vector3 localAxle = wheels[i].parent.InverseTransformDirection(right);
                wheels[i].localRotation = Quaternion.AngleAxis(angle, localUp)
                    * Quaternion.AngleAxis(wheelAngle, localAxle) * wheelRest[i];
            }
        }

        private void LateUpdate()
        {
            if (paused) return;
            Vector3 focus = car.position + Vector3.up * 1.0f;
            Vector3 wanted = cameraMode == 0
                ? focus - car.transform.forward * (7.7f + speed * .019f) + Vector3.up * 3.35f
                : focus + car.transform.forward * 1.43f + Vector3.up * .44f;
            if (cameraMode == 0 && Physics.SphereCast(focus, .25f, (wanted-focus).normalized,
                    out RaycastHit hit, Vector3.Distance(focus,wanted), 1, QueryTriggerInteraction.Ignore))
                wanted = focus + (wanted-focus).normalized * Mathf.Max(.8f, hit.distance - .23f);
            chaseCamera.transform.position = Vector3.SmoothDamp(chaseCamera.transform.position, wanted,
                ref cameraVelocity, cameraMode == 0 ? .19f : .043f);
            Vector3 targetLook = focus + car.transform.forward * (cameraMode == 0 ? 6.4f : 20f);
            lookPoint = Vector3.Lerp(lookPoint, targetLook, 1f - Mathf.Exp(-9f * Time.deltaTime));
            chaseCamera.transform.LookAt(lookPoint);
            chaseCamera.fieldOfView = Mathf.Lerp(chaseCamera.fieldOfView, 62f + speed * .085f, Time.deltaTime * 3);
        }

        private void ResetCar(bool notify)
        {
            car.position = StartPoint;
            car.rotation = Quaternion.identity;
            car.linearVelocity = Vector3.zero;
            car.angularVelocity = Vector3.zero;
            cameraVelocity = Vector3.zero;
            speed = 0;
            chaseCamera.transform.position = StartPoint + new Vector3(0,4.35f,-7.7f);
            lookPoint = StartPoint + new Vector3(0,1f,6.4f);
            if (notify) Tell("Returned to the starting bay");
        }

        private void Interact()
        {
            if (!CanInteract)
            {
                if (stage < 2 && FlatDistance(car.position, Target) < 15f)
                    Tell("Stop inside the marked bay");
                return;
            }

            if (stage == 0)
            {
                stage = 1;
                elapsed = 0;
                Tell("Seedlings loaded");
            }
            else
            {
                stage = 2;
                trips++;
                Tell("Seedlings delivered");
            }
        }

        private void Replay()
        {
            stage = 0;
            elapsed = 0;
            Tell("The next delivery is ready");
        }

        private void Tell(string message)
        {
            notice = message;
            noticeTimer = 3.5f;
        }

        private static float FlatDistance(Vector3 a, Vector3 b) => new Vector2(a.x-b.x,a.z-b.z).magnitude;

        private void SetPause(bool value)
        {
            paused = value;
            Time.timeScale = value ? 0 : 1;
            engine.mute = value;
        }

        private static Texture2D MakeMap()
        {
            Texture2D map = new(220,220,TextureFormat.RGBA32,false) { filterMode = FilterMode.Bilinear };
            for (int y = 0; y < 220; y++)
            for (int x = 0; x < 220; x++)
            {
                float px = (x / 219f - .5f) * 400, pz = (y / 219f - .5f) * 400;
                bool road = (NearStreet(px) && Mathf.Abs(pz) < 167) || (NearStreet(pz) && Mathf.Abs(px) < 167);
                bool parks = (px > 7 && px < 72 && pz > 8 && pz < 72)
                    || (px > -72 && px < -8 && pz > 88 && pz < 153)
                    || (px > 89 && px < 153 && pz > 90 && pz < 152);
                Color color = road ? new(.48f,.59f,.55f) : parks ? new(.27f,.43f,.32f) : new(.16f,.28f,.28f);
                map.SetPixel(x,y,color);
            }
            map.Apply();
            return map;
        }

        private static bool NearStreet(float value) => Mathf.Abs(value) <= 168 && Mathf.Abs(value - Mathf.Round(value / 80) * 80) < 6.9f;

        private void OnGUI()
        {
            if (title == null)
            {
                title = Style(26, FontStyle.Bold);
                label = Style(17, FontStyle.Bold);
                small = Style(13, FontStyle.Normal);
                large = Style(41, FontStyle.Bold);
                button = Style(16, FontStyle.Bold);
                button.alignment = TextAnchor.MiddleCenter;
            }

            float scale = Mathf.Min(Screen.width / 1280f, Screen.height / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale,scale,1));
            float w = Screen.width / scale, h = Screen.height / scale;

            Fill(new Rect(28,28,329,116), Ink);
            Fill(new Rect(28,28,329,3), Mint);
            Type(44,41,"MARGALLA DRIVE",title,Paper);
            Type(46,77,"CEDAR SECTOR  /  ISLAMABAD",small,Dim);
            Type(45,104,"Kestrel S1",label,Mint);

            Fill(new Rect(w-349,28,321,137), Ink);
            Fill(new Rect(w-349,28,321,3), Amber);
            Type(w-333,42,"NEIGHBORHOOD COURIER",small,Amber);
            Type(w-333,65, stage == 0 ? "Collect nursery seedlings" :
                stage == 1 ? "Deliver to Hillview Garden" : "Delivery complete",label,Paper);
            Type(w-333,93,stage == 0 ? "Cedar Nursery  •  Park in the bay" : stage == 1
                ? "Hillview Garden  •  Park in the bay" : $"Trips completed  {trips}   /   Last trip  {elapsed:0}s",small,Dim);
            Type(w-333,122,stage == 2 ? "TAB  Start another delivery" : $"{FlatDistance(car.position,Target):0} m to destination",label,Mint);
            DrawMap(new Rect(w-222,h-244,194,194));
            Fill(new Rect(w-222,h-50,194,22),Ink);
            Type(w-213,h-48,"M  Sector map",small,Paper);

            Fill(new Rect(28,h-156,223,92),Ink);
            Fill(new Rect(28,h-156,3,92),Mint);
            Type(43,h-151,$"{Mathf.RoundToInt(speed):00}",large,Paper);
            Type(125,h-130,"KM/H",small,Dim);
            Type(45,h-94, Vector3.Dot(car.linearVelocity,car.transform.forward) < -.5f ? "R  /  REVERSE" : "D  /  DRIVE",small,Mint);
            Fill(new Rect(28,h-52,630,24),Ink);
            Type(38,h-50,"WASD / Arrows   Drive     SPACE   Brake     V   Camera     R   Recover     ESC   Pause",small,Paper);

            if (CanInteract || noticeTimer > 0)
            {
                Fill(new Rect(w/2-205,h-115,410,42),Ink);
                Type(w/2-190,h-104,CanInteract
                    ? stage == 0 ? "E  •  Load seedlings" : "E  •  Deliver seedlings"
                    : notice,label,Amber);
            }

            if (mapOpen && !paused)
            {
                Fill(new Rect(w/2-280,h/2-287,560,574),Ink);
                Type(w/2-252,h/2-272,"Cedar Sector",title,Paper);
                DrawMap(new Rect(w/2-250,h/2-228,500,465));
                Type(w/2-250,h/2+249,"Mint  Your car     Amber  Destination     M / ESC  Close",small,Dim);
                if (Click(new Rect(w/2+188,h/2-276,64,34),"Close")) mapOpen = false;
            }

            if (paused)
            {
                Fill(new Rect(0,0,w,h),new Color(0,0,0,.48f));
                Fill(new Rect(w/2-169,h/2-155,338,310), Ink);
                Type(w/2-140,h/2-136,"Drive paused",title,Paper);
                if (Click(new Rect(w/2-140,h/2-81,280,46),"Resume")) SetPause(false);
                if (Click(new Rect(w/2-140,h/2-27,280,46),"Recover vehicle"))
                {
                    ResetCar(true);
                    SetPause(false);
                }
                if (Click(new Rect(w/2-140,h/2+27,280,46),muted ? "Vehicle sound  Off" : "Vehicle sound  On")) muted = !muted;
                if (Click(new Rect(w/2-140,h/2+81,280,46),"Quit game")) Application.Quit();
            }
        }

        private void DrawMap(Rect rect)
        {
            Fill(new Rect(rect.x-4,rect.y-4,rect.width+8,rect.height+8), Ink);
            GUI.DrawTexture(rect,districtMap);
            if (stage < 2) Dot(rect,Target,Amber,11);
            Dot(rect,car.position,Mint,9);
            Type(rect.x+7,rect.y+5,"N",label,Paper);
        }

        private static void Dot(Rect rect, Vector3 location, Color color, float size)
        {
            float x = rect.x + Mathf.Clamp01(location.x/400f+.5f)*rect.width;
            float y = rect.y + Mathf.Clamp01(.5f-location.z/400f)*rect.height;
            Fill(new Rect(x-size/2-2,y-size/2-2,size+4,size+4),Ink);
            Fill(new Rect(x-size/2,y-size/2,size,size),color);
        }

        private static GUIStyle Style(int size, FontStyle weight) => new(GUI.skin.label)
        {
            fontSize = size, fontStyle = weight, padding = new RectOffset(), clipping = TextClipping.Overflow
        };

        private static void Type(float x, float y, string text, GUIStyle style, Color color)
        {
            style.normal.textColor = color;
            GUI.Label(new Rect(x,y,700,style.fontSize+5),text,style);
        }

        private static void Fill(Rect rect, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect,Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private bool Click(Rect rect, string caption)
        {
            Fill(rect,rect.Contains(Event.current.mousePosition) ? new Color(.15f,.33f,.31f) : Deep);
            button.normal.textColor = Paper;
            return GUI.Button(rect,caption,button);
        }

        private IEnumerator Smoke(string output)
        {
            Directory.CreateDirectory(output);
            yield return new WaitForSeconds(1);
            ScreenCapture.CaptureScreenshot(Path.Combine(output,"01-FreeRoam.png"));
            bool blockedPickup = stage == 0;
            Interact();
            blockedPickup &= stage == 0;
            for (int i = 0; i < 4; i++) yield return new WaitForEndOfFrame();

            yield return DriveTestLeg(Pickup, true, 16);
            Interact();
            bool loaded = stage == 1;
            yield return null;
            ScreenCapture.CaptureScreenshot(Path.Combine(output,"02-Pickup.png"));
            yield return DriveTestLeg(new Vector3(-3.6f,0,72f), false, 10);
            yield return DriveTestLeg(new Vector3(10f,0,84f), false, 10);
            yield return DriveTestLeg(new Vector3(55f,0,84f), false, 12);
            yield return DriveTestLeg(Delivery, true, 18);
            Interact();
            bool completed = stage == 2 && trips == 1;
            yield return null;
            ScreenCapture.CaptureScreenshot(Path.Combine(output,"03-Delivery.png"));
            yield return new WaitForSeconds(1);
            Replay();
            bool replayed = stage == 0 && trips == 1;
            ResetCar(false);
            bool recovered = FlatDistance(car.position,StartPoint) < .1f && car.linearVelocity.magnitude < .1f;
            bool good = blockedPickup && loaded && completed && replayed && recovered && wheels.Length == 4;
            File.WriteAllText(Path.Combine(output,"PlayerSmoke.txt"),
                $"Windows player smoke test\nPremature pickup blocked: {blockedPickup}\nDrove to pickup and loaded: {loaded}\nDrove to delivery and completed: {completed}\nRepeat courier job: {replayed}\nVehicle recovery: {recovered}\nImported wheels: {wheels.Length}\nResult: {(good ? "PASS" : "FAIL")}\n");
            Application.Quit(good ? 0 : 2);
        }

        private IEnumerator DriveTestLeg(Vector3 destination, bool stop, float deadline)
        {
            float time = Time.time + deadline;
            while (Time.time < time)
            {
                Vector3 offset = destination - car.position;
                offset.y = 0;
                float distance = offset.magnitude;
                if (distance < (stop ? 1.15f : 5.3f)) break;
                float heading = Vector3.SignedAngle(car.transform.forward,offset,Vector3.up);
                turn = Mathf.Clamp(heading / 18f,-1,1);
                float desired = stop ? Mathf.Clamp(distance * 1.35f,8f,32f) : 24f;
                if (Mathf.Abs(heading) > 24) desired = Mathf.Min(desired,15f);
                throttle = speed < desired ? 1f : 0f;
                brake = speed > desired + 5f;
                yield return null;
            }
            if (stop)
            {
                throttle = 0;
                turn = 0;
                brake = true;
                yield return new WaitForSeconds(.8f);
            }
            Debug.Log($"Courier test waypoint {destination}, arrived at {car.position}, speed {speed:F1} km/h");
        }
    }
}
