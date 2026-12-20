(() => {
  const menuButton = document.querySelector('.bf-menu-toggle');
  const navigation = document.querySelector('#bf-primary-nav');
  if (menuButton && navigation) {
    menuButton.addEventListener('click', () => {
      const isOpen = menuButton.getAttribute('aria-expanded') === 'true';
      menuButton.setAttribute('aria-expanded', String(!isOpen));
      menuButton.setAttribute('aria-label', isOpen ? 'Open navigation' : 'Close navigation');
      menuButton.innerHTML = `<i class="bi ${isOpen ? 'bi-list' : 'bi-x-lg'}"></i>`;
      navigation.classList.toggle('is-open', !isOpen);
    });
    navigation.querySelectorAll('a').forEach((link) => link.addEventListener('click', () => {
      menuButton.setAttribute('aria-expanded', 'false');
      menuButton.setAttribute('aria-label', 'Open navigation');
      menuButton.innerHTML = '<i class="bi bi-list"></i>';
      navigation.classList.remove('is-open');
    }));
  }

  // Homepage FAQ accordion: expose the expanded state to assistive technology
  // and keep one answer open at a time for a tidy reading flow.
  document.querySelectorAll('.bf-faq-item').forEach((item, index) => {
    const button = item.querySelector('.bf-faq-q');
    const answer = item.querySelector('.bf-faq-body');
    if (!button || !answer) return;
    const answerId = answer.id || `bf-faq-answer-${index + 1}`;
    answer.id = answerId;
    button.setAttribute('aria-controls', answerId);
    answer.setAttribute('aria-hidden', 'true');
    button.addEventListener('click', () => {
      const willOpen = button.getAttribute('aria-expanded') !== 'true';
      document.querySelectorAll('.bf-faq-item.is-open').forEach((openItem) => {
        if (openItem === item) return;
        openItem.classList.remove('is-open');
        openItem.querySelector('.bf-faq-q')?.setAttribute('aria-expanded', 'false');
        openItem.querySelector('.bf-faq-body')?.setAttribute('aria-hidden', 'true');
      });
      item.classList.toggle('is-open', willOpen);
      button.setAttribute('aria-expanded', String(willOpen));
      answer.setAttribute('aria-hidden', String(!willOpen));
    });
  });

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
