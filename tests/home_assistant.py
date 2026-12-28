# A made-up Home Assistant for the tests: its WebSocket API with invented devices. Usage: home_assistant.py <camera picture> [port]. Ends by itself after a minute without a visitor.
import socket,base64,hashlib,struct,json,sys,threading,time
S={ "light.desk":("on",{"friendly_name":"Desk lamp","brightness":160}),"light.ceiling":("off",{"friendly_name":"Ceiling"}),"switch.fan":("on",{"friendly_name":"Heater plug"}),
"scene.movie":("2026-12-01",{"friendly_name":"Movie night"}),"climate.nest":("heat",{"friendly_name":"Nest thermostat","temperature":21,"current_temperature":19.5,"fan_modes":["on","off"],"fan_mode":"off","hvac_modes":["off","heat","cool"]}),
"media_player.kitchen":("playing",{"friendly_name":"Kitchen speaker","volume_level":0.35}),"lock.front":("locked",{"friendly_name":"Front door"}),"cover.garage":("closed",{"friendly_name":"Garage","device_class":"garage"}),
"sensor.t":("22.4",{"friendly_name":"Office","device_class":"temperature","unit_of_measurement":"°C"}),"lock.back":("locked",{"friendly_name":"Back door","code_format":"^\\d{4}$"}),"alarm_control_panel.home":("disarmed",{"friendly_name":"House alarm","code_format":"number"}),
"binary_sensor.window":("on",{"friendly_name":"Bathroom window","device_class":"window"}),"binary_sensor.leak":("on",{"friendly_name":"Washing machine","device_class":"moisture"}),"binary_sensor.update":("on",{"friendly_name":"Update ready","device_class":"update"}),
"camera.bell":("streaming",{"friendly_name":"Doorbell"}),"cover.bed":("closed",{"friendly_name":"Bed head","current_position":0}),"camera.porch":("idle",{"friendly_name":"Porch"}),"vacuum.v":("docked",{"friendly_name":"Vacuum"}),"button.desk_restart":("unknown",{"friendly_name":"Desk lamp Restart"}),"switch.secret":("on",{"friendly_name":"Secret"}),"light.dead":("unavailable",{"friendly_name":"Dead"})}
rung="unknown"; LATE=[]; far=[None]; near=[None]; calls=[]; PIC=open(sys.argv[1],'rb').read() if len(sys.argv)>1 else b''
def obj(e): return {"entity_id":e,"state":S[e][0],"attributes":S[e][1]}
def serve(c):
    h=b''
    while b'\r\n\r\n' not in h: h+=c.recv(4096)
    if b'/api/camera_proxy/' in h.split(b'\r\n')[0]:
        ok=b'Bearer test-token' in h; c.sendall((b'HTTP/1.1 200 OK' if ok else b'HTTP/1.1 401 No')+b'\r\nContent-Type: image/jpeg\r\nConnection: close\r\nContent-Length: '+str(len(PIC)).encode()+b'\r\n\r\n'+PIC); c.close(); return
    k=[l.split(b': ')[1] for l in h.split(b'\r\n') if l.lower().startswith(b'sec-websocket-key')][0]
    c.sendall(b'HTTP/1.1 101 X\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: '+base64.b64encode(hashlib.sha1(k+b'258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest())+b'\r\n\r\n')
    lk=threading.Lock()
    def send(o):
        d=json.dumps(o).encode()
        with lk: c.sendall(b'\x81'+(bytes([len(d)]) if len(d)<126 else b'\x7e'+struct.pack('>H',len(d)))+d)
    def rd(n):
        b=b''
        while len(b)<n:
            x=c.recv(n-len(b))
            if not x: raise EOFError
            b+=x
        return b
    if b"GET /far " in h: far[0]=send
    else: send({"type":"auth_required"})
    sub=0
    while True:
        a=rd(2); n=a[1]&127
        if n==126: n=struct.unpack('>H',rd(2))[0]
        m=rd(4); d=bytes(x^m[i%4] for i,x in enumerate(rd(n)))
        if a[0]&15==9:
            with lk: c.sendall(b"\x8a"+bytes([len(d)])+d)
        if a[0]&15!=1: continue
        o=json.loads(d); t=o["type"]
        if t=="far-answer": near[0]({"type":"answer","answer":o["sdp"]}); continue
        ok=lambda r:send({"id":o["id"],"type":"result","success":True,"result":r})
        if t=="auth": send({"type":"auth_ok" if o["access_token"]=="test-token" else "auth_invalid"})
        elif t=="subscribe_events":
            if o["event_type"]=="state_changed": sub=o["id"]
            ok(None)
        elif t=="get_states": ok([obj(e) for e in S])
        elif t.endswith("area_registry/list"): ok([{"area_id":"o","name":"Office"},{"area_id":"k","name":"Kitchen"}])
        elif t.endswith("device_registry/list"): ok([{"id":"d1","area_id":"k"}])
        elif t.endswith("entity_registry/list"): ok(LATE+[{"entity_id":"button.desk_restart","entity_category":"config","area_id":None,"device_id":None},{"entity_id":"switch.secret","hidden_by":"user","entity_category":None,"area_id":None,"device_id":None},{"entity_id":"light.desk","hidden_by":None,"entity_category":None,"area_id":"o","device_id":None},{"entity_id":"camera.bell","platform":"nest","area_id":None,"device_id":"dbell"},{"entity_id":"event.bell_chime","platform":"nest","area_id":None,"device_id":"dbell"},{"entity_id":"climate.nest","platform":"nest","area_id":None,"device_id":None},{"entity_id":"media_player.kitchen","area_id":None,"device_id":"d1"}])
        elif t=="camera/capabilities": ok({"frontend_stream_types":["web_rtc"] if o["entity_id"] in("camera.bell","camera.new") else ["hls"]})
        elif t=="camera/webrtc/get_client_config": ok({"configuration":{},"dataChannel":"dataSendChannel"})
        elif t=="camera/webrtc/candidate": ok(None)
        elif t=="camera/webrtc/offer":
            kinds=[l.split()[0] for l in o["offer"].splitlines() if l.startswith("m=")]; print("offer",kinds,flush=True); ok(None); i=o["id"]; near[0]=lambda e,i=i:send({"id":i,"type":"event","event":e})
            near[0]({"type":"session","session_id":"s1"}); far[0]({"offer":o["offer"]}) if far[0] else near[0]({"type":"error","code":"x","message":"nobody at the far end"})
        elif t=="unsubscribe_events": print("stream closed",flush=True); ok(None)
        elif t=="call_service":
            e=o["target"]["entity_id"]; print(o["domain"],o["service"],e,o["service_data"],flush=True)
            if S[e][1].get("code_format") and o["service_data"].get("code")!="2468": send({"id":o["id"],"type":"result","success":False,"error":{"code":"x","message":"Invalid code"}}); continue
            ok(None)
            if o["service"]=="set_temperature":
                global rung; now=time.strftime("%Y-%m-%dT%H:%M:%S",time.gmtime())+".%03d+00:00"%(time.time()%1*1000); send({"id":sub,"type":"event","event":{"event_type":"state_changed","data":{"entity_id":"event.bell_chime","old_state":{"state":rung},"new_state":{"state":now,"attributes":{"device_class":"doorbell","event_type":"doorbell_chime"}}}}}); rung=now
            if o["service"] in("set_fan_timer","set_fan_mode"): S[e][1]["fan_mode"]="on" if o["domain"]=="nest" else "off"; send({"id":sub,"type":"event","event":{"data":{"entity_id":e,"new_state":obj(e)}}})
            if o["service"]=="set_fan_mode":
                S["camera.new"]=("streaming",{"friendly_name":"Drive"}); S["switch.late"]=("on",{"friendly_name":"Late"}); LATE.append({"entity_id":"switch.late","hidden_by":"user","area_id":None,"device_id":None})
                for k in("camera.new","switch.late"): send({"id":sub,"type":"event","event":{"event_type":"state_changed","data":{"entity_id":k,"new_state":obj(k)}}})
                for k in("switch.late","light.desk"): send({"id":sub+1,"type":"event","event":{"event_type":"entity_registry_updated","data":{"action":"update","entity_id":k}}})
            to={"unlock":"unlocked","lock":"locked","alarm_disarm":"disarmed","alarm_arm_away":"armed_away","open_cover":"open","close_cover":"closed","turn_on":"on","turn_off":"off","start":"cleaning"}.get(o["service"])
            if to: time.sleep(.4); S[e]=(to,S[e][1]); send({"id":sub,"type":"event","event":{"data":{"entity_id":e,"new_state":obj(e)}}})
            if o["service"]=="toggle": S[e]=("off" if S[e][0]=="on" else "on",S[e][1]); send({"id":sub,"type":"event","event":{"data":{"entity_id":e,"new_state":obj(e)}}})
s=socket.create_server(("127.0.0.1",int(sys.argv[2]) if len(sys.argv)>2 else 18123)); s.settimeout(58)
try:
    while True:
        c,_=s.accept(); threading.Thread(target=lambda:serve(c),daemon=True).start()
except TimeoutError: pass
