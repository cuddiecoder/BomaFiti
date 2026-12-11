(() => {
  const revealItems = document.querySelectorAll('[data-aos]');
  if (!revealItems.length) return;

  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  if (reducedMotion || !('IntersectionObserver' in window)) {
    revealItems.forEach((item) => item.classList.add('bf-in-view'));
    return;
  }

  revealItems.forEach((item) => {
    const delay = Number.parseInt(item.getAttribute('data-aos-delay') || '0', 10);
    if (Number.isFinite(delay) && delay > 0) item.style.setProperty('--aos-delay', `${delay}ms`);
  });

  const observer = new IntersectionObserver((entries, activeObserver) => {
    entries.forEach((entry) => {
      if (!entry.isIntersecting) return;
      entry.target.classList.add('bf-in-view');
      activeObserver.unobserve(entry.target);
    });
  }, { threshold: 0.12, rootMargin: '0px 0px -36px 0px' });

  revealItems.forEach((item) => observer.observe(item));
})();
