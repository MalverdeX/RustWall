use windows::{
    core::{Interface, Result, HSTRING},
    Win32::{
        Foundation::{GENERIC_READ, HMODULE},
        Graphics::{
            Direct3D::D3D_DRIVER_TYPE_HARDWARE,
            Direct3D11::*,
            Dxgi::{Common::*, *},
            Imaging::*,
        },
        System::{
            Com::{CoCreateInstance, CLSCTX_INPROC_SERVER},
            WinRT::Composition::ICompositorInterop,
        },
    },
    UI::Composition::{Compositor, ICompositionSurface},
};
pub fn is_image(path: &str) -> bool {
    matches!(
        path.rsplit('.')
            .next()
            .unwrap_or("")
            .to_ascii_lowercase()
            .as_str(),
        "jpg" | "jpeg" | "png" | "bmp"
    )
}
pub fn supported(path: &str) -> bool {
    is_image(path) || path.to_ascii_lowercase().ends_with(".mp4")
}
pub struct Still {
    pub surface: ICompositionSurface,
    pub size: (u32, u32),
    _chain: IDXGISwapChain1,
}
pub unsafe fn load(comp: &Compositor, path: &str) -> Result<Still> {
    let factory: IWICImagingFactory =
        CoCreateInstance(&CLSID_WICImagingFactory, None, CLSCTX_INPROC_SERVER)?;
    let decoder = factory.CreateDecoderFromFilename(
        &HSTRING::from(path),
        None,
        GENERIC_READ,
        WICDecodeMetadataCacheOnDemand,
    )?;
    let source = WICConvertBitmapSource(&GUID_WICPixelFormat32bppBGRA, &decoder.GetFrame(0)?)?;
    let (mut w, mut h) = (0, 0);
    source.GetSize(&mut w, &mut h)?;
    if w == 0 || h == 0 || w > 16384 || h > 16384 || w * h > 64000000 {
        return Err(windows::core::Error::from(
            windows::Win32::Foundation::E_INVALIDARG,
        ));
    }
    let mut bytes = vec![0; (w * h * 4) as usize];
    source.CopyPixels(std::ptr::null(), w * 4, &mut bytes)?;
    let mut dev = None;
    let mut ctx = None;
    D3D11CreateDevice(
        None,
        D3D_DRIVER_TYPE_HARDWARE,
        HMODULE::default(),
        D3D11_CREATE_DEVICE_BGRA_SUPPORT,
        None,
        D3D11_SDK_VERSION,
        Some(&mut dev),
        None,
        Some(&mut ctx),
    )?;
    let dev = dev.unwrap();
    let dx: IDXGIDevice = dev.cast()?;
    let fac: IDXGIFactory2 = dx.GetAdapter()?.GetParent()?;
    let desc = DXGI_SWAP_CHAIN_DESC1 {
        Width: w,
        Height: h,
        Format: DXGI_FORMAT_B8G8R8A8_UNORM,
        SampleDesc: DXGI_SAMPLE_DESC {
            Count: 1,
            Quality: 0,
        },
        BufferUsage: DXGI_USAGE_RENDER_TARGET_OUTPUT,
        BufferCount: 2,
        Scaling: DXGI_SCALING_STRETCH,
        SwapEffect: DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL,
        AlphaMode: DXGI_ALPHA_MODE_IGNORE,
        ..Default::default()
    };
    let chain = fac.CreateSwapChainForComposition(&dev, &desc, None)?;
    let surface = comp
        .cast::<ICompositorInterop>()?
        .CreateCompositionSurfaceForSwapChain(&chain)?;
    let buf: ID3D11Texture2D = chain.GetBuffer(0)?;
    ctx.unwrap()
        .UpdateSubresource(&buf, 0, None, bytes.as_ptr().cast(), w * 4, 0);
    chain.Present(0, DXGI_PRESENT(0)).ok()?;
    Ok(Still {
        surface,
        size: (w, h),
        _chain: chain,
    })
}
