// Vệt máu quanh tầm nhìn báo tình trạng máu của người chơi: máu càng thấp vệt càng đậm và càng
// loang vào giữa. Hình vệt lấy từ một texture có alpha (giữa trong, viền là máu), mặc định là
// Assets/Textures/BloodVignette.png.
//
// Cùng cách làm với FlashbangOverlay (xem shader đó): trong VR, Canvas Screen Space Overlay
// không hiện trên kính, nên phải dán một tấm quad ngay trước mắt. Quad đó lại bị tường / súng /
// tay che, vì vậy ZTest Always + Queue Overlay để vẽ sau cùng và bỏ qua chiều sâu.
//
// Các macro UNITY_*_STEREO là bắt buộc cho VR. Thiếu chúng thì ở Single Pass Instanced lớp phủ
// sẽ lệch hoặc chỉ hiện một mắt.
Shader "VR SWAT/Damage Vignette"
{
    Properties
    {
        // Ảnh vệt máu. Alpha của ảnh quyết định chỗ nào có máu: giữa alpha 0, viền alpha cao.
        // Mặc định "black" (alpha 0) để khi quên gán texture thì không bôi đỏ kín màn.
        _SplatterTex ("Ảnh vệt máu", 2D) = "black" {}

        // Nhân vào màu của ảnh. Để trắng là giữ nguyên màu gốc, chỉnh tối đi cho máu sẫm hơn.
        _Color ("Nhuộm màu", Color) = (1, 1, 1, 1)

        // Script điều khiển: 0 = không thấy gì, 1 = đậm nhất.
        _Intensity ("Độ đậm", Range(0, 1)) = 0

        // Phóng ảnh to ra để vệt loang vào giữa tầm nhìn. 0 = vừa khít màn, 1 = loang vào nhiều nhất.
        _Spread ("Loang vào giữa", Range(0, 1)) = 0

        // Dáng alpha của vệt. > 1 = chỉ chỗ máu đặc mới hiện (vệt gọn), < 1 = mấy giọt mờ cũng hiện rõ.
        _MaskPower ("Độ gắt của vệt", Range(0.25, 4)) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Overlay"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "DamageVignette"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Intensity;
                half _Spread;
                half _MaskPower;
            CBUFFER_END

            TEXTURE2D(_SplatterTex);
            SAMPLER(sampler_SplatterTex);

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;

                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                if (_Intensity <= 0.0001h)
                    discard;

                // Lấy UV theo pixel trên màn chứ không theo UV của quad: quad phủ ~174 độ nên UV
                // của nó không ứng với tầm nhìn thực. Ở Single Pass Instanced hàm này trả về UV
                // riêng của từng mắt, nên mỗi mắt có vệt căn đúng giữa tầm nhìn của nó.
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);

                // Phóng to quanh tâm màn: ảnh nở ra, phần viền máu bị đẩy vào trong tầm nhìn.
                uv = 0.5 + (uv - 0.5) * (1.0 + _Spread);

                // Kẹp lại thay vì phụ thuộc Wrap Mode của texture: ra ngoài mép thì lặp lại hàng
                // pixel ngoài cùng (vốn là máu), không bị ảnh tile ra giữa màn.
                uv = saturate(uv);

                half4 splatter = SAMPLE_TEXTURE2D(_SplatterTex, sampler_SplatterTex, uv);

                half mask = pow(saturate(splatter.a), _MaskPower);

                return half4(splatter.rgb * _Color.rgb, mask * _Intensity * _Color.a);
            }
            ENDHLSL
        }
    }

    Fallback "Universal Render Pipeline/Unlit"
}
