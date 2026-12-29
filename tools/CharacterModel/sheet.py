"""Cut the figures out of a reference sheet and bring them to one scale."""
import re
from pathlib import Path

import numpy as np

import pixels

HEIGHT = 1024
NAMES = {
    "front": r"front|正面|前",
    "side": r"side|left|right|側面|横|左|右",
    "back": r"back|rear|背面|後|裏",
}
IMAGES = {".png", ".jpg", ".jpeg", ".webp", ".bmp", ".tga", ".tif", ".tiff"}


def figure_mask(image, tolerance):
    """Everything the background, entered from the border, cannot reach. A white body on white paper
    stays whole as long as its outline is closed."""
    if (image[..., 3] < 0.5).mean() > 0.02:
        return image[..., 3] >= 0.5
    border = np.concatenate([image[0], image[-1], image[:, 0], image[:, -1]])[:, :3]
    paper = np.median(border, axis=0)
    alike = np.abs(image[..., :3] - paper).max(axis=2) <= tolerance
    labels, _ = pixels.components(alike)
    outside = np.unique(np.concatenate([labels[0], labels[-1], labels[:, 0], labels[:, -1]]))
    return ~np.isin(labels, outside[outside != 0])


def figures(mask):
    """Column ranges of the figures, left to right. Text and small marks are dropped."""
    labels, sizes = pixels.components(mask)
    sizes[0] = 0
    boxes = []
    for label in np.flatnonzero(sizes >= max(sizes.max() * 0.02, 16)):
        rows, columns = np.where(labels == label)
        boxes.append([columns.min(), columns.max() + 1, rows.min(), rows.max() + 1, {int(label)}])
    boxes.sort(key=lambda box: box[0])
    groups = []
    for box in boxes:
        if groups and box[0] < groups[-1][1]:
            last = groups[-1]
            last[1], last[2], last[3] = max(last[1], box[1]), min(last[2], box[2]), max(last[3], box[3])
            last[4] |= box[4]
        else:
            groups.append(box)
    tallest = max((group[3] - group[2] for group in groups), default=0)
    return [(group, np.isin(labels, list(group[4]))) for group in groups if group[3] - group[2] > tallest * 0.6]


def cut(image, box, mask):
    left, right, top, bottom = box[:4]
    part = image[top:bottom, left:right].copy()
    inside = mask[top:bottom, left:right]
    # Average only the inked side of the edge, so that paper does not tint the outline.
    part[..., :3] = pixels.bleed(part[..., :3], inside)
    part[..., 3] = inside
    width = max(1, round((right - left) * HEIGHT / (bottom - top)))
    return pixels.resize(part, HEIGHT, width)


def side_facing(view):
    """Toes point forward: compare the soles with the ankles."""
    mask = view[..., 3] >= 0.5
    columns = np.arange(mask.shape[1])
    foot = mask[int(HEIGHT * 0.965):].any(axis=0)
    ankle = mask[int(HEIGHT * 0.88):int(HEIGHT * 0.92)].any(axis=0)
    if not foot.any() or not ankle.any():
        return "left", 0.0
    shift = float((columns[foot].min() + columns[foot].max() - columns[ankle].min() - columns[ankle].max()) / 2)
    return ("left" if shift < 0 else "right"), abs(shift) / HEIGHT


def read_sheet(source, order, tolerance):
    source = Path(source)
    files = [source] if source.is_file() else sorted(
        item for item in source.iterdir() if item.suffix.lower() in IMAGES)
    if not files:
        raise ValueError(f"画像がありません: {source}")
    views, notes = {}, []
    if len(files) == 1:
        image = pixels.load(files[0])
        found = figures(figure_mask(image, tolerance))
        if len(found) != len(order):
            raise ValueError(f"絵から {len(found)} 体を見つけましたが、--order は {len(order)} 体です。"
                             "向きの並びか --tolerance を直すか、向きごとの画像に分けてください。")
        for name, (box, mask) in zip(order, found):
            views[name] = cut(image, box, mask)
        notes.append("1 枚の絵を左から " + "、".join(order) + " として切り分けた。")
    else:
        for name, pattern in NAMES.items():
            match = [item for item in files if re.search(pattern, item.stem, re.IGNORECASE)]
            if not match:
                continue
            if len(match) > 1:
                notes.append(f"{name} の候補が複数あり、{match[0].name} を使った: " + "、".join(m.name for m in match))
            image = pixels.load(match[0])
            found = figures(figure_mask(image, tolerance))
            if not found:
                raise ValueError(f"人物を切り出せません: {match[0]}")
            views[name] = cut(image, *max(found, key=lambda item: item[1].sum()))
            notes.append(f"{name}: {match[0].name}")
    missing = [name for name in ("front", "side") if name not in views]
    if missing:
        raise ValueError("必要な向きの絵がありません: " + "、".join(missing) + "。ファイル名に 正面・横・背面 などを入れてください。")
    if "back" not in views:
        notes.append("背面の絵がない。背中には正面の色を写す。")
    return views, notes
