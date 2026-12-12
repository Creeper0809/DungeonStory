function openModal(it) {
  const variants = document.getElementById('m-variants');
  variants.replaceChildren();
  variants.hidden = !it.variants;

  function choose(image, button) {
    zoomed = false;
    mImg.src = IMAGE_DATA[image.rel];
    mImg.alt = it.variants ? `${it.name} · ${image.label}` : it.name;
    mImg.style.width = '';
    mImg.style.height = '';
    document.getElementById('m-zoom').textContent = '픽셀 4× 보기';
    document.getElementById('m-title').textContent =
      `${it.name}${it.variants ? ' · ' + image.label : ''} (${image.w}×${image.h})`;
    const info = document.getElementById('m-info');
    info.replaceChildren();
    if (it.gridSizes) {
      const size = document.createElement('div');
      size.textContent = `게임 점유: ${it.gridSizes.map(([w, h]) => `${w}×${h}칸`).join(' / ')} · 1칸 = 64×64px · ${it.gridAligned ? '게임 크기에 맞춘 PNG' : it.sourceKind === 'single' ? '실사용 PNG' : '공통 작업 캔버스'}`;
      info.append(size);
    }
    for (const [label, value] of [['파일', image.file], ['작업 원본', image.orig],
      ...(it.gridAligned ? [['게임 발행본', 'Assets/Art/Environment/FacilityGrid/facilities.png']] : [])]) {
      const line = document.createElement('div');
      const code = document.createElement('code');
      code.textContent = value;
      line.append(label + ': ', code);
      info.append(line);
    }
    const downloads = document.createElement('div');
    for (const [label, path] of [['PNG 원화', IMAGE_DATA[image.rel]], ['Aseprite 편집 원본', it.editablePath]]) {
      if (!path) continue;
      const link = document.createElement('a');
      link.href = path;
      link.download = path.split('/').pop();
      link.textContent = label;
      link.style.marginRight = '16px';
      link.style.color = '#a7c7ff';
      downloads.append(link);
    }
    info.append(downloads);
    variants.querySelectorAll('button').forEach(b => b.setAttribute('aria-pressed', String(b === button)));
  }

  if (it.variants) {
    for (const [kind, label] of [['state', '상태별 그림'], ['layer', '분리 레이어']]) {
      const images = it.variants.filter(v => v.kind === kind);
      if (!images.length) continue;
      const group = document.createElement('div');
      group.className = 'variant-group';
      const heading = document.createElement('strong');
      heading.textContent = label;
      group.append(heading);
      for (const image of images) {
        const button = document.createElement('button');
        button.className = 'btn variant';
        button.title = image.file;
        button.setAttribute('aria-label', `${label} · ${image.label}`);
        button.setAttribute('aria-pressed', 'false');
        const thumb = document.createElement('img');
        thumb.src = IMAGE_DATA[image.rel];
        thumb.alt = '';
        button.append(thumb, image.label);
        button.onclick = () => choose(image, button);
        group.append(button);
      }
      variants.append(group);
    }
    const representative = it.variants.find(v => v.rel === it.representative);
    const button = [...variants.querySelectorAll('button')].find(b => b.title === representative.file);
    choose(representative, button);
  } else {
    choose(it);
  }
  modal.classList.add('open');
}
