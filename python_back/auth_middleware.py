"""
Python API uchun JWT autentifikatsiya middleware.
.NET bilan bir xil JWT Secret Key ishlatadi — shared token tekshiruvi.

Foydalanish:
    from auth_middleware import verify_token
    
    @router.post("/analyze")
    async def analyze(user=Depends(verify_token), ...):
        # user — JWT payload (user_id, role va h.k.)
"""
import hmac

import jwt
from fastapi import Header, HTTPException, Depends
from config import JWT_SECRET, JWT_ALGORITHM, PROXY_SHARED_KEY


def _require_proxy(proxy_key):
    """
    So'rov .NET proksi orqali kelganini tekshiradi (`PROXY_SHARED_KEY` berilgan bo'lsa).

    Token foydalanuvchiniki bo'lgani uchun uning o'zi yetarli emas: Python API
    tashqaridan ochiq bo'lsa, xodim shu token bilan .NET dagi tekshiruvlarni
    (tarif limiti, klinika va xodimni tokendan olish) chetlab o'ta olardi.
    """
    if not PROXY_SHARED_KEY:
        return
    if not proxy_key or not hmac.compare_digest(proxy_key.encode(), PROXY_SHARED_KEY.encode()):
        raise HTTPException(
            status_code=403,
            detail="Bu xizmatga faqat platforma API si orqali murojaat qilinadi."
        )


async def verify_token(authorization: str = Header(None), x_nmed_proxy_key: str = Header(None)):
    """
    Authorization header dan Bearer token ni tekshiradi.
    JWT_SECRET sozlanmagan bo'lsa — C5 talabiga ko'ra xatolik chiqariladi.
    """
    _require_proxy(x_nmed_proxy_key)

    # C5 talabi: JWT_SECRET bo'lmasa silent bypass taqiqlangan
    if not JWT_SECRET:
        raise HTTPException(
            status_code=500,
            detail="Server konfiguratsiya xatosi: JWT_SECRET sozlanmagan."
        )

    if not authorization:
        raise HTTPException(
            status_code=401,
            detail="Authorization header topilmadi. Bearer token kerak."
        )

    # "Bearer <token>" formatini parse qilish
    parts = authorization.split(" ")
    if len(parts) != 2 or parts[0].lower() != "bearer":
        raise HTTPException(
            status_code=401,
            detail="Authorization header formati noto'g'ri. 'Bearer <token>' kerak."
        )

    token = parts[1]

    try:
        # .NET tomondan yaratilgan JWT ni dekod qilish
        payload = jwt.decode(
            token,
            JWT_SECRET,
            algorithms=[JWT_ALGORITHM],
            options={
                "verify_aud": False,  # .NET audience tekshiruvini o'tkazish
                "verify_iss": False,  # .NET issuer tekshiruvini o'tkazish
            }
        )
        return payload

    except jwt.ExpiredSignatureError:
        raise HTTPException(status_code=401, detail="Token muddati o'tgan.")
    except jwt.InvalidTokenError as e:
        raise HTTPException(status_code=401, detail=f"Token noto'g'ri: {str(e)}")
