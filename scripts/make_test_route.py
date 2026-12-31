"""Generate the LCF100-DT test route map and tables.

The route reuses the BveEX sample's BaseMap track/station scenery.
Speed codes are written directly in Section.Begin as the last index (CS-ATC style):
    9=0/0, 10=20/0, 11=28/19, 12=28/27, 13=38/27,
    14=38/37, 15=59/37, 16=59/58, 17=74/58, 18=74/73.
"""

from __future__ import annotations

import glob
import os


ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "TestScenario", "LCF100Test")
TS04_DIR = os.path.join(OUT, "TS04")

STATIONS = [
    (1, "一桥", 0),
    (2, "二川", 1500),
    (3, "三田", 3000),
    (4, "四谷", 4500),
    (5, "五日市", 6000),
    (6, "六合(着)", 7500),
]

# (section start, LCF code index, comment)
SECTIONS = [
    (0, 18, "1站台 74/73"),
    (300, 17, "74/58"),
    (650, 16, "59/58"),
    (1000, 15, "59/37"),
    (1350, 14, "2站台 38/37"),
    (1650, 13, "38/27"),
    (1950, 12, "28/27"),
    (2350, 11, "28/19"),
    (2850, 14, "3站台 38/37"),
    (3150, 13, "38/27"),
    (3450, 12, "28/27"),
    (3850, 11, "28/19"),
    (4350, 14, "4站台 38/37"),
    (4650, 13, "38/27"),
    (4950, 12, "28/27"),
    (5350, 11, "28/19"),
    (5850, 14, "5站台 38/37"),
    (6150, 13, "38/27"),
    (6450, 12, "28/27"),
    (6850, 10, "20/0"),
    (7350, 9, "6站台 0/0"),
    (7650, 9, "0/0"),
]


def signal_csv() -> str:
    # 9=0/0, 10=20/0 -> red; 11..13 -> caution; 14..18 -> clear.
    aspects = []
    glows = []
    for idx in range(19):
        if idx <= 10:
            aspects.append("Signal50")
            glows.append("Glare50")
        elif idx <= 13:
            aspects.append("Signal51")
            glows.append("Glare51")
        else:
            aspects.append("Signal52")
            glows.append("Glare52")
    return (
        "BveTs Signal Aspects List 2.00\n"
        "# LCF100-DT speed-code index -> signal appearance.\n"
        "# 9=0/0 and 10=20/0 are stop aspects; 11..13 caution; 14..18 clear.\n"
        "lcf," + ",".join(aspects) + "\n"
        "," + ",".join(glows) + "\n"
    )


def stations_csv() -> str:
    rows = [
        "BveTs Station List 2.00:utf-8",
        "#stationKey,stationName,arrivalTime,departureTime,stoppageTime,defaultTime,signalFlag,alightingTime,passengers,arrivalSoundKey,departureSoundKey,doorReopen,stuckInDoor",
        "1_1,一桥,,09:55:00,20,09:53:30,1,0,0,,,0.175,0",
        "1_2,二川,09:57:00,09:57:30,15,09:57:00,0,2,0,,,0.175,0",
        "1_3,三田,09:59:30,10:00:00,15,09:59:30,0,10,0,,,0.175,0",
        "1_4,四谷,10:02:30,10:04:30,20,10:02:30,0,2,0,,,0.175,0",
        "1_5,五日市,10:06:30,10:07:00,15,10:06:30,0,2,0,,,0.175,0",
        "1_6,六合(着),10:09:30,t,20,10:09:30,0,10,0,,,0.175,0",
    ]
    return "\n".join(rows) + "\n"


def structures_csv() -> str:
    lines = [
        "BveTs Structure List 2.00:utf-8",
        "# Trackside04_BVE (TS04) models split into single-Mesh .x parts for BVE 6.",
    ]
    for path in sorted(glob.glob(os.path.join(TS04_DIR, "*_[0-9][0-9].x"))):
        filename = os.path.basename(path)
        key = "TS04_" + os.path.splitext(filename)[0]
        lines.append(f"{key},TS04\\{filename}")
    return "\n".join(lines) + "\n"


def model_parts(name: str) -> list[str]:
    return sorted(
        os.path.basename(p)
        for p in glob.glob(os.path.join(TS04_DIR, f"{name}_[0-9][0-9].x"))
    )


def place_model(name: str, x: float, y: float, z: float) -> list[str]:
    lines = []
    for filename in model_parts(name):
        key = "TS04_" + os.path.splitext(filename)[0]
        lines.append(
            f"\tStructure['{key}'].Put('0', {x:g}, {y:g}, {z:g}, 0, 0, 0, 0, 0);"
        )
    return lines


def map_txt() -> str:
    # Build in position order so beacons/structures land before the next section marker.
    events: dict[float, list[str]] = {}
    for start, code, comment in SECTIONS:
        body = [f"\tSection.Begin({code}, {code}, {code}, {code}, {code});  # {comment}"]
        if start > 0:
            body.append("\tSignal['lcf'].Put(0, '0', 2.8, 1.0);")
            body.extend(place_model("B_FS2500", 0, 0, -1.2))
        body.extend(place_model("B_FS2500", 0, 0, 1.2))
        events.setdefault(float(start), []).extend(body)

    for sid, name, stop in STATIONS:
        if stop >= 20:
            events.setdefault(float(stop - 20), []).extend([
                f"\t# 第{sid}站 {name}：PSD 联动线圈（停车位置前 20m）",
                f"\tBeacon.Put(1002, 0, {sid});",
            ] + place_model("A_Loop", 0, 0, 0))
        events.setdefault(float(stop), []).extend([
            f"\t# 第{sid}站 {name}：停车位置正下方美标 B 型应答器 + 墙柜",
            f"\tBeacon.Put(1001, 0, {sid});",
        ] + place_model("C_Wayside", 0, 0, 0))

    lines = [
        "BveTs Map 2.02:utf-8",
        "",
        "include '..\\..\\BaseMap.txt';",
        "",
        "BveEx.MapPlugin.Load('LCF100MapPluginUsing.xml');",
        "Structure.Load('Structures.csv');",
        "Signal.Load('Signal.csv');",
        "Station.Load('Stations.csv');",
        "",
        "# LCF100-DT 测试线路",
        "# 速度码由 Section.Begin 的索引直接给出：9=0/0、10=20/0、11=28/19、12=28/27、",
        "# 13=38/27、14=38/37、15=59/37、16=59/58、17=74/58、18=74/73。",
        "# Signal.csv 决定索引对应的信号外观；MAP 插件只在 PSD 打开时把站台/下一闭塞强制为 9。",
        "# 每个闭塞边界前后各放一套 FS2500 调谐单元（B_FS2500 的分件全部同址放置）。",
        "# 每站停车位置放美标 B 型应答器+墙柜（C_Wayside 分件）；前 20m 放 PSD 联动线圈（A_Loop 分件）。",
        "# 第一站停车点在起点 0m，前方没有 20m 空间，因此不放置联动线圈。",
        "",
    ]
    for pos in sorted(events):
        lines.append(f"{pos:g};")
        lines.extend(events[pos])
        lines.append("")
    return "\n".join(lines).rstrip() + "\n"


def main() -> None:
    os.makedirs(OUT, exist_ok=True)
    with open(os.path.join(OUT, "Map.txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write(map_txt())
    with open(os.path.join(OUT, "Signal.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write(signal_csv())
    with open(os.path.join(OUT, "Stations.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write(stations_csv())
    with open(os.path.join(OUT, "Structures.csv"), "w", encoding="utf-8", newline="\n") as f:
        f.write(structures_csv())
    print("generated route files in", OUT)


if __name__ == "__main__":
    main()
