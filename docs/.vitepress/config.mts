import { defineConfig } from 'vitepress';

export default defineConfig({
  title: 'SharpServiceCollection',
  description:
    'Compile-time, AOT-friendly attributed dependency injection, modular IServiceCollection registration, and post-build IServiceProvider operations for .NET.',
  base: '/SharpServiceCollection/',
  cleanUrls: true,
  lastUpdated: true,

  themeConfig: {
    nav: [
      { text: 'Getting Started', link: '/' },
      { text: 'Attributed DI', link: '/attributed-di/getting-started' },
      { text: 'Modular Registration', link: '/service-registration/modular-orchestration' },
      { text: 'Reference', link: '/reference/diagnostics' }
    ],

    sidebar: [
      {
        text: 'Getting Started',
        items: [
          { text: 'Installation & Overview', link: '/' }
        ]
      },
      {
        text: 'Attributed DI',
        items: [
          { text: 'Getting Started', link: '/attributed-di/getting-started' },
          { text: 'Keys, Enumerables, Priority & Generics', link: '/attributed-di/advanced-options' },
          { text: 'Reflection Registration', link: '/attributed-di/reflection' }
        ]
      },
      {
        text: 'Modular Registration',
        items: [
          { text: 'Multi-Project Orchestration', link: '/service-registration/modular-orchestration' },
          { text: 'Post-Build Operations', link: '/service-registration/post-build-operations' }
        ]
      },
      {
        text: 'Reference',
        items: [
          { text: 'Architecture & Performance', link: '/reference/architecture-and-performance' },
          { text: 'Configuration & Opt-Out', link: '/reference/configuration-and-opt-out' },
          { text: 'Diagnostics (SSC001-SSC013)', link: '/reference/diagnostics' }
        ]
      }
    ],

    search: {
      provider: 'local'
    },

    socialLinks: [
      { icon: 'github', link: 'https://github.com/md-redwan-hossain/SharpServiceCollection' }
    ],

    footer: {
      message: 'Released under the Apache-2.0 License.',
      copyright: 'Copyright (c) Md. Redwan Hossain'
    }
  }
});
