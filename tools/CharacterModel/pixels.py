"""Image, raster and distance helpers. Uses only what Blender ships with (bpy and numpy).

Arrays are [row, column] with row 0 at the top. Colors are the stored sRGB values, 0 to 1.
"""
import bpy
import numpy as np


def load(path):
    image = bpy.data.images.load(str(path), check_existing=False)
    try:
        width, height = image.size
        if not width or not height:
            raise ValueError(f"画像を読めません: {path}")
        data = np.empty(width * height * 4, dtype=np.float32)
        image.pixels.foreach_get(data)
        return data.reshape(height, width, 4)[::-1].copy()
    finally:
        bpy.data.images.remove(image)


def save(path, pixels):
    height, width = pixels.shape[:2]
    if pixels.shape[2] == 3:
        pixels = np.dstack([pixels, np.ones((height, width), np.float32)])
    image = bpy.data.images.new("aige_save", width, height, alpha=True)
    try:
        image.alpha_mode = "STRAIGHT"
        image.pixels.foreach_set(np.clip(pixels[::-1], 0, 1).astype(np.float32).ravel())
        image.filepath_raw = str(path)
        image.file_format = "PNG"
        image.save()
    finally:
        bpy.data.images.remove(image)


def nearest(mask):
    """For every pixel, the row and column of a nearest True pixel (jump flooding)."""
    height, width = mask.shape
    if not mask.any():
        raise ValueError("塗られた画素がありません。")
    rows, columns = np.mgrid[0:height, 0:width].astype(np.int32)
    best_row = np.where(mask, rows, -1).astype(np.int32)
    best_column = np.where(mask, columns, -1).astype(np.int32)
    best = np.where(mask, 0.0, np.inf)
    step = 1
    while step < max(height, width):
        step *= 2
    steps = []
    while step >= 1:
        steps.append(step)
        step //= 2
    for step in [*steps, 1]:
        for dy in (-step, 0, step):
            for dx in (-step, 0, step):
                if (dy == 0 and dx == 0) or abs(dy) >= height or abs(dx) >= width:
                    continue
                to = (slice(max(0, -dy), height - max(0, dy)), slice(max(0, -dx), width - max(0, dx)))
                of = (slice(max(0, dy), height - max(0, -dy)), slice(max(0, dx), width - max(0, -dx)))
                row, column = best_row[of].copy(), best_column[of].copy()
                distance = np.where(row < 0, np.inf,
                                    (rows[to] - row) ** 2.0 + (columns[to] - column) ** 2.0)
                better = distance < best[to]
                best[to] = np.where(better, distance, best[to])
                best_row[to] = np.where(better, row, best_row[to])
                best_column[to] = np.where(better, column, best_column[to])
    return best_row, best_column, np.sqrt(best)


def depth_inside(mask):
    """Distance from each True pixel to the nearest False pixel. Outside the image counts as False."""
    padded = np.pad(~mask, 1, constant_values=True)
    return nearest(padded)[2][1:-1, 1:-1]


def bleed(colors, mask):
    """Spread the colors under mask over the pixels outside it."""
    row, column, _ = nearest(mask)
    return colors[row, column]


def components(mask):
    """4-connected labels (0 = background) and the size of each label, found from row runs."""
    labels = np.zeros(mask.shape, np.int32)
    parent = [0]

    def root(index):
        while parent[index] != index:
            parent[index] = parent[parent[index]]
            index = parent[index]
        return index

    previous = []
    for y in range(mask.shape[0]):
        edges = np.flatnonzero(np.diff(np.concatenate([[0], mask[y].astype(np.int8), [0]])))
        current = []
        at = 0
        for start, end in edges.reshape(-1, 2):
            label = 0
            while at < len(previous) and previous[at][1] <= start:
                at += 1
            index = at
            while index < len(previous) and previous[index][0] < end:
                other = root(previous[index][2])
                if label == 0:
                    label = other
                elif other != label:
                    parent[max(label, other)] = min(label, other)
                    label = min(label, other)
                index += 1
            if label == 0:
                label = len(parent)
                parent.append(label)
            labels[y, start:end] = label
            current.append((start, end, label))
        previous = current
    roots = np.array([root(index) for index in range(len(parent))])
    used, compact = np.unique(roots, return_inverse=True)
    labels = compact[labels]
    return labels, np.bincount(labels.ravel(), minlength=len(used))


def resize(pixels, height, width):
    """Box average when shrinking, bilinear when growing."""
    for axis, size in ((0, height), (1, width)):
        count = pixels.shape[axis]
        if size == count:
            continue
        moved = np.moveaxis(pixels, axis, 0)
        if size < count:
            total = np.concatenate([np.zeros((1, *moved.shape[1:])), np.cumsum(moved, axis=0, dtype=np.float64)])
            at = np.linspace(0, count, size + 1)
            low = np.minimum(at.astype(int), count - 1)
            part = (at - low).reshape(-1, *([1] * (moved.ndim - 1)))
            edge = total[low] * (1 - part) + total[low + 1] * part
            moved = (edge[1:] - edge[:-1]) * (size / count)
        else:
            at = np.clip((np.arange(size) + 0.5) * count / size - 0.5, 0, count - 1)
            low = np.minimum(at.astype(int), max(count - 2, 0))
            part = (at - low).reshape(-1, *([1] * (moved.ndim - 1)))
            moved = moved[low] * (1 - part) + moved[np.minimum(low + 1, count - 1)] * part
        pixels = np.moveaxis(moved, 0, axis)
    return pixels.astype(np.float32)


def sample(pixels, x, y):
    """Bilinear color at pixel positions (centers at .5)."""
    height, width = pixels.shape[:2]
    x = np.clip(np.asarray(x) - 0.5, 0, width - 1)
    y = np.clip(np.asarray(y) - 0.5, 0, height - 1)
    left, top = x.astype(int), y.astype(int)
    right, bottom = np.minimum(left + 1, width - 1), np.minimum(top + 1, height - 1)
    u, v = (x - left)[..., None], (y - top)[..., None]
    return ((pixels[top, left] * (1 - u) + pixels[top, right] * u) * (1 - v)
            + (pixels[bottom, left] * (1 - u) + pixels[bottom, right] * u) * v)


def raster(triangles, height, width):
    """Cover pixels with 2D triangles. Returns the face per pixel (-1 = none), its barycentric
    weights, and how many triangles strictly cover each pixel center."""
    faces = np.full((height, width), -1, np.int32)
    weights = np.zeros((height, width, 3), np.float32)
    covers = np.zeros((height, width), np.int32)
    low = np.maximum(np.floor(triangles.min(axis=1) - 0.5).astype(int), 0)
    high = np.minimum(np.ceil(triangles.max(axis=1) + 0.5).astype(int), [width, height])
    for index, ((ax, ay), (bx, by), (cx, cy)) in enumerate(triangles.astype(float).tolist()):
        area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax)
        x0, y0 = low[index]
        x1, y1 = high[index]
        if abs(area) < 1e-12 or x0 >= x1 or y0 >= y1:
            continue
        x = np.arange(x0, x1) + 0.5
        y = (np.arange(y0, y1) + 0.5)[:, None]
        b = ((x - ax) * (cy - ay) - (y - ay) * (cx - ax)) / area
        c = ((bx - ax) * (y - ay) - (by - ay) * (x - ax)) / area
        a = 1 - b - c
        inside = (a >= -1e-6) & (b >= -1e-6) & (c >= -1e-6)
        if not inside.any():
            continue
        window = (slice(y0, y1), slice(x0, x1))
        covers[window] += (a > 1e-3) & (b > 1e-3) & (c > 1e-3)
        faces[window][inside] = index
        weights[window][inside] = np.stack([a, b, c], axis=-1)[inside]
    return faces, weights, covers


def draw_dot(pixels, x, y, radius, color):
    height, width = pixels.shape[:2]
    rows, columns = np.ogrid[:height, :width]
    pixels[(rows - y) ** 2 + (columns - x) ** 2 <= radius ** 2, :3] = color
    if pixels.shape[2] == 4:
        pixels[(rows - y) ** 2 + (columns - x) ** 2 <= radius ** 2, 3] = 1


def draw_line(pixels, start, end, radius, color):
    count = int(max(abs(end[0] - start[0]), abs(end[1] - start[1])) / max(radius, 1)) + 2
    for t in np.linspace(0, 1, count):
        draw_dot(pixels, start[0] + (end[0] - start[0]) * t, start[1] + (end[1] - start[1]) * t, radius, color)
